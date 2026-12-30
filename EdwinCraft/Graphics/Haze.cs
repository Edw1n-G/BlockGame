namespace EdwinCraft.Graphics;

/// <summary>What hides the distance around the viewer beside the end of the loaded terrain.</summary>
/// <param name="End">Blocks until everything is hidden.</param>
/// <param name="InCloud">0..1: how far everything, the sky too, turns white.</param>
/// <param name="Gray">0..1: how far the blue of the sky is lost under rain clouds.</param>
public readonly record struct Haze(float End, float InCloud, float Gray);
