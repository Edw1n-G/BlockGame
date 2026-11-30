using EdwinCraft.Benchmarks.Comparison;

namespace EdwinCraft.Tests;

public class BenchmarkComparatorTests
{
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NonFinitePolicyCannotProduceVerdicts(double value)
    {
        ComparisonPolicy[] policies = [new(PracticalPercent: value), new(AbsoluteDeltaNs: value),
            new(NearZeroNs: value), new(MaxCvPercent: value), new(UncertaintyMultiplier: value)];
        foreach (var policy in policies)
            Assert.Throws<ArgumentException>(() => Comparator.Compare(Fixture("positive-before"), Fixture("positive-after"), true, policy));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1d)]
    public void InvalidSamplesAndAllocationsBlockGate(double value)
    {
        var before = Fixture("positive-before");
        var after = Fixture("positive-after");
        foreach (var observation in new[] { after.Cases[0] with { BytesPerOperation = value },
            after.Cases[0] with { SamplesNs = Enumerable.Repeat(value, 30).ToArray() } })
            Assert.Equal(3, Comparator.Compare(before, after with { Cases = [observation] }, true).GateExitCode);
    }

    [Fact]
    public void MissingAllocationCannotPassAndKnownRegressionSurvivesMissingRows()
    {
        var before = Fixture("positive-before");
        var after = Fixture("positive-after");
        Assert.Equal(3, Comparator.Compare(before, after with { Cases = [after.Cases[0] with { BytesPerOperation = null }] }, true).GateExitCode);
        var missing = before.Cases[0] with { Scenario = ScenarioContract.Create("missing", 1, "operation", new { }) };
        Assert.Equal(2, Comparator.Compare(after with { Cases = [after.Cases[0], missing] }, before, true).GateExitCode);
    }

    private static BenchmarkRun Fixture(string name) => ControlFixtures.Run(name);
    [Fact] public void IdenticalCodeNullControlNeverClaimsImprovementOrRegression()
    {
        var rows=Comparator.Compare(Fixture("null-a"),Fixture("null-b"),calibration:true).Rows;
        Assert.Equal(4,rows.Length); Assert.All(rows,r=>Assert.Equal("inconclusive",r.Status));
    }
    [Fact] public void PositiveControlDetectsLargeEffectButIsNotAProductionBaseline()
    {
        var a=Fixture("positive-before"); var b=Fixture("positive-after");
        var row=Assert.Single(Comparator.Compare(a,b,calibration:true).Rows);
        Assert.Equal("improved",row.Status); Assert.InRange(row.PercentChange!.Value,-98,-96);
        Assert.Equal("not comparable",Assert.Single(Comparator.Compare(a,b).Rows).Status);
    }
    [Fact] public void NoisyOutsideMapControlsAreInconclusive()
    {
        var rows=Comparator.Compare(Fixture("null-a"),Fixture("null-b"),calibration:true).Rows.Where(r=>r.ScenarioId.Contains("outside-"));
        Assert.Equal(2,rows.Count()); Assert.All(rows,r=> {Assert.Equal("inconclusive",r.Status);Assert.Null(r.Ratio);Assert.Null(r.PercentChange);});
    }
    [Fact] public void EarlyReturnTo28NsDoesNotProduce9999PercentHeadline()
    {
        var row=Assert.Single(Comparator.Compare(Fixture("early-before"),Fixture("early-after"),calibration:true).Rows);
        Assert.Equal("inconclusive",row.Status); Assert.Null(row.Ratio); Assert.Null(row.PercentChange); Assert.NotNull(row.AbsoluteDeltaNs);
    }
    [Fact] public void ScenarioIdentityDoesNotDependOnTypeOrMethodNames()
    {
        var a=Fixture("positive-before"); var b=Fixture("positive-after");
        Assert.NotEqual(a.Cases[0].CaseId,b.Cases[0].CaseId);
        Assert.Equal("improved",Assert.Single(Comparator.Compare(a,b,calibration:true).Rows).Status);
    }
    [Fact] public void ReversedPositiveControlDetectsRegressionAndAllocationIncrease()
    {
        var row=Assert.Single(Comparator.Compare(Fixture("positive-after"),Fixture("positive-before"),calibration:true).Rows);
        Assert.Equal("regressed",row.Status);Assert.Equal("increased",row.AllocationStatus);
    }
    [Fact] public void MeasuredDeliberateSlowdownIsANegativeControl()
    {
        var row=Assert.Single(Comparator.Compare(Fixture("positive-after"),Fixture("positive-before"),calibration:true).Rows);
        Assert.Equal("regressed",row.Status);Assert.True(row.PercentChange>50);Assert.Equal("increased",row.AllocationStatus);
    }
    [Fact] public void FixturesHitTheirTargetCv()
    {
        (string Name, double[] TargetPercent)[] fixtures =
        [
            ("null-a", [1.0, 1.5, 8.0, 8.0]),
            ("null-b", [1.0, 1.5, 8.0, 8.0]),
            ("positive-before", [1.0]),
            ("positive-after", [1.0]),
            ("early-before", [2.0]),
            ("early-after", [2.0])
        ];
        foreach (var (name, targetPercent) in fixtures)
        {
            var cases = Fixture(name).Cases;
            Assert.Equal(targetPercent.Length, cases.Length);
            for (int i = 0; i < cases.Length; i++)
            {
                var samples = cases[i].SamplesNs;
                Assert.Equal(30, samples.Length);
                double mean = samples.Average();
                double sd = Math.Sqrt(samples.Sum(value => Math.Pow(value - mean, 2)) / (samples.Length - 1));
                Assert.InRange(100 * sd / mean, targetPercent[i] - 0.3, targetPercent[i] + 0.3);
            }
        }
    }
    [Fact] public void ProductionVerdictRequiresMatchingOutputEvidence()
    {
        var a=Fixture("positive-before") with {Kind="revision",EngineClean=true,EngineRevision=new string('a',40)};
        var b=Fixture("positive-after") with {Kind="revision",EngineClean=true,EngineRevision=new string('b',40)};
        Assert.Equal("not comparable",Assert.Single(Comparator.Compare(a,b).Rows).Status);
        a=a with {Cases=[a.Cases[0] with {OutputFingerprint="same-output"}]};
        b=b with {Cases=[b.Cases[0] with {OutputFingerprint="same-output"}]};
        Assert.Equal("improved",Assert.Single(Comparator.Compare(a,b).Rows).Status);
        Assert.Equal("not comparable",Assert.Single(Comparator.Compare(a,b with {Cases=[b.Cases[0] with {OutputFingerprint="changed-output"}]}).Rows).Status);
    }
    [Theory]
    [InlineData("unit")][InlineData("version")][InlineData("input")][InlineData("environment")]
    [InlineData("missing")][InlineData("failed")][InlineData("smoke")][InlineData("duplicate")]
    public void IncompatibleEvidenceCannotWin(string mutation)
    {
        var a=Fixture("positive-before"); var b=Fixture("positive-after"); var c=b.Cases[0];
        b=mutation switch {
            "unit"=>b with {Cases=[c with {Scenario=c.Scenario with {Unit="fresh-set"}}]},
            "version"=>b with {Cases=[c with {Scenario=c.Scenario with {Version=2}}]},
            "input"=>b with {Cases=[c with {Scenario=ScenarioContract.Create(c.Scenario.Id,1,c.Scenario.Unit,new {different=true})}]},
            "environment"=>b with {EnvironmentFingerprint="another machine"},
            "missing"=>b with {Cases=[]}, "failed"=>b with {Cases=[c with {Success=false}]}, "smoke"=>b with {Mode="Smoke"},
            "duplicate"=>b with {Cases=[c,c]}, _=>throw new Exception()};
        Assert.All(Comparator.Compare(a,b,calibration:true).Rows,r=>Assert.Equal("not comparable",r.Status));
    }
    [Fact] public void NearZeroAndZeroAllocationAreHandledSeparately()
    {
        var a=Fixture("positive-before"); var b=Fixture("positive-after");
        a=a with {Cases=[a.Cases[0] with {SamplesNs=Enumerable.Repeat(0d,15).ToArray(),BytesPerOperation=0}]};
        b=b with {Cases=[b.Cases[0] with {BytesPerOperation=0}]};
        var row=Assert.Single(Comparator.Compare(a,b,calibration:true).Rows);
        Assert.Equal("inconclusive",row.Status); Assert.Null(row.Ratio);Assert.Null(row.PercentChange);Assert.Equal(0,row.AllocationDeltaBytes);
    }
    [Fact] public void MissingAllocationIsUnavailableRatherThanZero()
    {
        var a=Fixture("positive-before"); var b=Fixture("positive-after"); b=b with {Cases=[b.Cases[0] with {BytesPerOperation=null}]};
        var row=Assert.Single(Comparator.Compare(a,b,calibration:true).Rows);
        Assert.Null(row.AllocationDeltaBytes);Assert.Equal("unavailable",row.AllocationStatus);
    }
    [Fact] public void StatisticalWarningsAndNoiseSuppressVerdicts()
    {
        var a=Fixture("positive-before"); var b=Fixture("positive-after");
        foreach (var observation in new[]{b.Cases[0] with {Diagnostics=["MultimodalDistribution"]},b.Cases[0] with {SamplesNs=Enumerable.Range(0,20).Select(i=>i%2==0?1d:100000d).ToArray()}})
            Assert.Equal("inconclusive",Assert.Single(Comparator.Compare(a,b with {Cases=[observation]},calibration:true).Rows).Status);
    }
}
