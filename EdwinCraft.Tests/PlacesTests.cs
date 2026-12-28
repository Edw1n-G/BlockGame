using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Tests;

public sealed class PlacesTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("places-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void NamesAreTrimmedAndLimited()
    {
        var places = new Places();
        Assert.Null(places.Add("  ", 0, 0, 0));
        Assert.Equal("Haus", places.Add(" Haus ", 1, 2, 3)!.Name);
        Assert.Equal(Places.MaxNameLength, places.Add(new string('x', 100), 1, 2, 3)!.Name!.Length);
        while (places.Own.Count < Places.MaxOwn) places.Add("a", 0, 0, 0);
        Assert.Null(places.Add("b", 0, 0, 0));
    }

    [Fact]
    public void TheTargetFollowsTheBedAndGoesWithItsPlace()
    {
        var places = new Places();
        places.SetBed((1, 2, 3));
        places.Head(places.Bed);
        places.SetBed((4, 5, 6));
        Assert.Equal((4, PlaceKind.Bed), (places.Target!.X, places.Target.Kind));
        places.SetBed(null);
        Assert.Null(places.Target);
        var mine = places.Add("Mine", 0, 0, 0)!;
        places.Head(mine);
        places.Remove(mine);
        Assert.Null(places.Target);
        places.Head(mine);
        Assert.Null(places.Target);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PlacesAndTargetAreSaved(int target)
    {
        var places = new Places();
        places.SetBed((9, 9, 9));
        places.SetDeath(7, 8, 9);
        places.Add("Haus", 1, 2, 3);
        places.Add("Haus", -4, 5, -6);
        places.Head(places.All.ElementAt(target));
        Assert.True(PlacesSave.From(places).TrySave(_folder.FullName));

        var loaded = new Places();
        loaded.SetBed((9, 9, 9));
        PlacesSave.TryLoad(_folder.FullName)!.Restore(loaded);
        Assert.Equal(places.All.Select(p => (p.Kind, p.Name, p.X, p.Y, p.Z)), loaded.All.Select(p => (p.Kind, p.Name, p.X, p.Y, p.Z)));
        Assert.Same(loaded.All.ElementAt(target), loaded.Target);
    }

    [Fact]
    public void ABrokenFileLosesOnlyWhatCannotBeRead()
    {
        string file = Path.Combine(_folder.FullName, PlacesSave.FileName);
        File.WriteAllText(file, """{ "Own": [ null, { "Name": "a", "Position": [1] }, { "Name": "b", "Position": [1, 2, 3] } ], "Target": 2 }""");
        var places = new Places();
        PlacesSave.TryLoad(_folder.FullName)!.Restore(places);
        Assert.Equal("b", Assert.Single(places.Own).Name);
        Assert.Same(places.Own[0], places.Target);
        File.WriteAllText(file, "{ broken");
        Assert.Null(PlacesSave.TryLoad(_folder.FullName));
    }

    [Fact]
    public void DirectionsStartInTheNorthAndTurnRight()
    {
        Assert.Equal(0, Directions.Of(0, -1), 3);
        Assert.Equal(90, Directions.Of(1, 0), 3);
        Assert.Equal(180, Directions.Of(0, 1), 3);
        Assert.Equal(270, Directions.Of(-1, 0), 3);
        Assert.Equal(20, Directions.Turn(350, 10), 3);
        Assert.Equal(-20, Directions.Turn(10, 350), 3);
        Assert.Equal(0, Directions.Point(359));
        Assert.Equal(1, Directions.Point(50));
        Assert.Equal(new Vector3(3, 1, 0), Directions.Way(new(1, 1, 1), new(4, 2, 1)));
    }
}
