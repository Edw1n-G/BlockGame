using EdwinCraft.Input;
using Silk.NET.Input;
using Silk.NET.Maths;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.States;

/// <summary>Defines the lifecycle of menu and gameplay states.</summary>
public interface IStates
{
    /// <summary>Enters the state with window, graphics, shared input, and state-transition services.</summary>
    void Enter(Gpu gpu, IInputContext inputContext, InputManager inputManager, StateManager manager);
    
    void Update(double delta);
    
    /// <summary>Draws the state on the main thread into <see cref="Gpu.Screen"/>.</summary>
    void Render(double delta);
    
    void FramebufferResize(Vector2D<int> newSize);
    
    /// <summary>Saves what the player would lose: an error ends the program right after this, without <see cref="TryExit"/>.</summary>
    void SaveAfterError() { }

    /// <summary>Attempts to release state resources. Retry while false; do not update or render after the first attempt.</summary>
    bool TryExit();
}
