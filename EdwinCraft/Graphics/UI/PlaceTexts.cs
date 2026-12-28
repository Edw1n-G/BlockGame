using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI;

/// <summary>How places, distances and compass points are written.</summary>
internal static class PlaceTexts
{
    /// <summary>Closer than this counts as being there.</summary>
    private const float Near = 2;

    public static string NameOf(Place place) => place.Kind switch
    {
        PlaceKind.Bed => T("places.bed"),
        PlaceKind.Death => T("places.death"),
        _ => place.Name ?? ""
    };

    /// <summary>The way from the player's feet to the middle of a place.</summary>
    public static Vector3 WayTo(Place place, Vector3 feet) => Directions.Way(feet, new Vector3(place.X + 0.5f, place.Y, place.Z + 0.5f));

    /// <summary>"230 m", or kilometres from 1,000 on.</summary>
    public static string Distance(float blocks) => blocks < 1000 ? T("stats.metres", blocks) : T("stats.kilometres", blocks / 1000);

    /// <summary>"230 m nach NO".</summary>
    public static string Describe(Vector3 way)
    {
        float distance = new Vector2(way.X, way.Z).Length();
        return distance < Near ? T("places.here") : T("places.way", Distance(distance), Point(Directions.Point(Directions.Of(way.X, way.Z))));
    }

    /// <summary>The short name of one of the eight compass points (<see cref="Directions.Point"/>).</summary>
    public static string Point(int point) => T("compass.points").Split(' ') is { Length: 8 } names ? names[point] : "";
}
