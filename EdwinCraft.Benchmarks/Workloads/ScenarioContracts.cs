using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Harness;

namespace EdwinCraft.Benchmarks.Workloads;

public static class ScenarioContracts
{
    public static bool NeedsNative(string family) => family is "mesh" or "mesh-lod1" or "mesh-lod2" or "mesh-bitmask" or "terrain" or "noise" or "scheduler";
    public static ScenarioContract Create(string family, string scenario, object? dependencies = null, object? extraParameters = null)
    {
        object Coordinates(SelectionTarget t) => new {x=t.Center.X,y=t.Center.Y,z=t.Center.Z,horizontal=t.Horizontal,vertical=t.Vertical,lod=0};
        object inputs; string unit; string timing="normal";
        switch (family)
        {
            case "mesh-pages":
                inputs = new { slabBytes = 64 * 1024 * 1024, pageFaces = MeshPageBenchmarks.PageSize(scenario), maxSlabs = 8,
                    chunks = 256, initial = "1 + i*73 % 4096", replacement = "1 + i*97 % 4096",
                    order = "even slots then odd; allocate replacement before freeing old; release all; warmed slabs" };
                unit = "one-256-chunk-upload-remesh-unload-cycle"; break;
            case "requestor-cold" when scenario == "origin":
            case "requestor-coalescing" when scenario == "diagonal-burst":
                bool burst = family == "requestor-coalescing";
                inputs = new { horizontal = RequestorWorkload.Horizontal, vertical = RequestorWorkload.Vertical,
                    origin = new { x = 0, y = 0, z = 0 }, lod = 0, diagonalSteps = burst ? RequestorWorkload.BurstLength : 0,
                    step = new { x = 1, y = 0, z = 1 }, gateFirstRequest = burst,
                    setup = "empty requestor and provider, scheduler without workers",
                    includes = "initial notification through task completion and generation job enqueue" };
                unit = burst ? "one-overlapping-notification-burst" : "one-cold-requestor-population";
                break;
            case "frustum":
                int distance = FrustumWorkload.Distance(scenario);
                inputs = new { distance, vertical = distance, lod = 0,
                    camera = new { x = 0, y = 150, z = 0, yaw = -90, pitch = -45, fov = 45, aspect = 4.0 / 3.0, near = 0.1, far = 1500 },
                    storage = "ellipsoid coordinate array", operation = "one six-plane AABB test per coordinate" };
                unit = "one-complete-frustum-scan"; break;
            case "selection-cold":
                var (coldCenter, coldH, coldV) = WorkloadCatalog.Selection(scenario);
                inputs = new { x = coldCenter.X, y = coldCenter.Y, z = coldCenter.Z, horizontal = coldH, vertical = coldV,
                    lod = 0, includes = "fresh planner, shape, scratch lists, active-set population", excludes = "provider, locks, tasks" };
                unit = "one-cold-selection-population"; break;
            case "block-access":
                inputs=new {positions=BlockAccessWorkload.Positions(scenario).Select(p=>new {p.X,p.Y,p.Z}).ToArray(),
                    blocks="4096 ushort values: local linear index + 1",loaded=scenario!="missing",lod=0,
                    includes="256 provider lookups and checksum",setup="preloaded chunks; no mutations"};
                unit="one-batch-of-256-world-block-reads"; break;
            case "selection-full":
                var (center,h,v)=WorkloadCatalog.Selection(scenario);
                inputs=new {x=center.X,y=center.Y,z=center.Z,horizontal=h,vertical=v,lod=0,storage="fresh complete HashSet"};
                unit="one-fresh-complete-set"; break;
            case "selection-movement":
                inputs=new {initial=Coordinates(SelectionMovementWorkload.Start),path=SelectionMovementWorkload.Path(scenario).Select(Coordinates).ToArray(),
                    setup="one complete warm path",includes="selection, set difference, active-set updates",excludes="provider, locks, tasks"};
                unit="one-closed-movement-path"; if(scenario=="same") timing="early-return"; break;
            case "physics-raycast" when scenario is "axis-hit" or "diagonal-miss":
                inputs = new { start = new[] { -8.5, 3.5, 4.5 }, direction = scenario == "axis-hit" ? new[] { 1, 0, 0 } : new[] { 1, 1, 1 },
                    maxDistance = 48, solidBlock = new[] { 16, 3, 4 }, blockId = 1, lod = 0 };
                unit = "one-world-voxel-raycast"; break;
            case "provider-load" when scenario == "three-readers-one-writer":
                inputs = new { readers = 3, writers = 1, operationsPerLane = ProviderLoadBenchmarks.OperationsPerLane,
                    chunks = "eight contiguous chunks along +X from origin, LOD0",
                    reads = "local (1,1,1), ID = chunk X + 1", writes = "local (1,2,1), alternating 1 and 2 per sweep",
                    includes = "reader task launch, four-lane barrier, provider access and join" };
                unit = "one-concurrent-provider-access-batch"; break;
            case "scheduler" when scenario is "one-worker" or "four-workers":
                inputs = new { workers = scenario == "one-worker" ? 1 : 4, jobs = SchedulerBenchmarks.JobsPerBatch,
                    producer = 1, priority = "cycle NextFrame, Interactive, Streaming, Background", payload = "preallocated counting jobs",
                    includes = "enqueue through last job signal", dependencies };
                unit = "one-512-job-batch"; break;
            case "mesh":
            case "mesh-lod1":
            case "mesh-lod2":
            case "mesh-bitmask":
                int meshLod = family switch { "mesh-lod1" => 1, "mesh-lod2" => 2, _ => 0 };
                string? frozen=null;
                if(scenario=="frozen-terrain")
                {
                    using var stream=typeof(MeshWorkload).Assembly.GetManifestResourceStream("FrozenTerrain.json")!;
                    frozen=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
                }
                inputs=new {scenario,lod=meshLod,center=new {x=0,y=0,z=0},neighbors=26,frozen,
                    pool="representative warmed provider lists, return inside operation",
                    mesher=family=="mesh-bitmask" ? "bitmask" : null,dependencies};
                unit=$"one-lod{meshLod}-build-and-return-buffers"; break;
            case "terrain":
                var t=WorkloadCatalog.Terrain(scenario);
                inputs=new {seed=t.Seed,x=t.Coord.X,y=t.Coord.Y,z=t.Coord.Z,lod=0,mapSize=100,nodeTree=WorkloadCatalog.NodeTree,dependencies};
                unit="one-generated-chunk"; if(t.Kind=="outside") timing="diagnostic"; break;
            case "noise":
                var n=WorkloadCatalog.Noise(scenario);
                inputs=new {seed=n.Seed,n.X,n.Y,n.Z,sizeX=16,sizeY=17,sizeZ=16,step=1,nodeTree=WorkloadCatalog.NodeTree,dependencies};
                unit="one-noise-grid-with-array"; break;
            default: throw new ArgumentException("Unknown scenario family: "+family);
        }
        if(NeedsNative(family) && dependencies is null) throw new InvalidOperationException("Native/content identity required for "+family);
        return ScenarioContract.Create(family+"/"+scenario,family switch { "terrain" => 3, "scheduler" or "noise" => 2, _ => 1 },unit,new {definition=inputs,parameters=extraParameters},timing);
    }
}
