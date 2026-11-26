using EdwinCraft.Input;
using EdwinCraft.Window;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;

namespace EdwinCraft.States
{
    /// <summary>Runs the window loop and applies deferred transitions between application states.</summary>
    public class StateManager
    {
        private IStates? _nextState;
        
        private IStates _currentState = null!;
        
        private GL _gl = null!;
        
        private IInputContext _inputContext = null!;
        private InputManager _inputManager = null!;
        
        public void Run()
        {
            WindowSetup.CreateWindow();
        
            WindowSetup.Window.Load += onLoad;
            WindowSetup.Window.Render += onRender;
            WindowSetup.Window.Update += onUpdate;
            WindowSetup.Window.FramebufferResize += onFramebufferResize;
            WindowSetup.Window.Closing += () => _currentState?.Exit();
        
            WindowSetup.Run();
        
            WindowSetup.Window.Dispose();
        }

        private void onLoad()
        {
            _gl = WindowSetup.Window.CreateOpenGL();
            _inputContext = WindowSetup.Window.CreateInput();
            
            _inputManager = new InputManager();
            _inputManager.Initialize(_inputContext);
            
            WindowSetup.BindWindowActions(_inputManager);
            
            _currentState = new Menu();
            _currentState.Enter(_gl, _inputContext, _inputManager, this);
            if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options != null) StateChange(new Game());
        }

        private void onRender(double delta)
        {
            _currentState.Render(delta);
        }

        /// <summary>Updates the active state, then applies any scheduled transition.</summary>
        private void onUpdate(double delta)
        {
            _currentState.Update(delta);
            
            if (_nextState != null)
            {
                _currentState.Exit();
                _currentState = _nextState;
                _currentState.Enter(_gl, _inputContext, _inputManager, this);
                _nextState = null;
            }
        }

        private void onFramebufferResize(Vector2D<int> newSize)
        {
            _currentState.FramebufferResize(newSize);
        }

        /// <summary>Schedules a state transition for the end of the update callback.</summary>
        public void StateChange(IStates newState)
        {
            _nextState = newState;
        }
        
        /// <summary>Disposes the graphics API object; this does not close the window.</summary>
        public void CloseEngine()
        {
            _gl.Dispose();
        }
    }
}