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
        private readonly Action<IStates> _enterState;
        private readonly Action _disposeWindowResources;
        private bool _exiting;
        private bool _closing;
        private bool _closed;

        public StateManager()
        {
            _enterState = state => state.Enter(_gl, _inputContext, _inputManager, this);
            _disposeWindowResources = () => { _inputContext?.Dispose(); _gl?.Dispose(); };
        }

        internal StateManager(IStates initial, Action<IStates> enterState, Action? disposeWindowResources = null)
        {
            _currentState = initial;
            _enterState = enterState;
            _disposeWindowResources = disposeWindowResources ?? (() => { });
        }
        
        public void Run()
        {
            WindowSetup.CreateWindow();
        
            WindowSetup.Window.Load += onLoad;
            WindowSetup.Window.Render += onRender;
            WindowSetup.Window.Update += onUpdate;
            WindowSetup.Window.FramebufferResize += onFramebufferResize;
            // Closing can fire inside Render or input callbacks. Defer disposal until
            // the loop has unwound, retaining the native context throughout retries.
            WindowSetup.Window.Closing += () =>
            {
                _closing = true;
                _inputManager.Enabled = false;
            };
            WindowSetup.Run(TryShutdown);
        }

        private void onLoad()
        {
            _gl = WindowSetup.Window.CreateOpenGL();
            _inputContext = WindowSetup.Window.CreateInput();
            
            _inputManager = new InputManager();
            _inputManager.Initialize(_inputContext);
            _inputManager.Bindings.Apply(EdwinCraft.Core.Settings.GameSettings.Current.KeyBindings);
            EdwinCraft.Core.Content.UiText.Load(EdwinCraft.Core.Settings.GameSettings.Current.Language
                ?? EdwinCraft.Core.Content.UiText.ForSystem(System.Globalization.CultureInfo.CurrentUICulture));
            
            PrintedKeys.Install(WindowSetup.Window);
            WindowSetup.BindWindowActions(_inputManager);
            
            _currentState = new Menu();
            _currentState.Enter(_gl, _inputContext, _inputManager, this);
            if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options != null) StateChange(new Game());
            else if (CharacterPreview.Options != null) StateChange(new CharacterPreview());
            else if (TreePreview.Options != null) StateChange(new TreePreview());
        }

        internal void onRender(double delta)
        {
            if (!_exiting && !_closing) _currentState.Render(delta);
        }

        /// <summary>Updates the active state, then applies any scheduled transition.</summary>
        internal void onUpdate(double delta)
        {
            if (_closing) return;
            if (!_exiting) _currentState.Update(delta);
            if (_closing) return;
            
            if (_nextState != null)
            {
                _exiting = true;
                if (_inputManager != null) _inputManager.Enabled = false;
                if (!_currentState.TryExit()) return;
                var next = _nextState;
                _nextState = null;
                _currentState = next;
                _exiting = false;
                _enterState(_currentState);
                if (_inputManager != null && !_closing) _inputManager.Enabled = true;
            }
        }

        internal void onFramebufferResize(Vector2D<int> newSize)
        {
            if (!_exiting && !_closing) _currentState.FramebufferResize(newSize);
        }

        internal bool TryShutdown()
        {
            if (_closed) return true;
            _closing = true;
            if (_inputManager != null) _inputManager.Enabled = false;
            _nextState = null;
            if (_currentState?.TryExit() == false) return false;
            _disposeWindowResources();
            _closed = true;
            return true;
        }

        /// <summary>Schedules a state transition for the end of the update callback.</summary>
        public void StateChange(IStates newState)
        {
            _nextState = newState;
        }
        
        /// <summary>Requests shutdown; resources remain valid until state cleanup succeeds outside the window loop.</summary>
        public void CloseEngine()
        {
            WindowSetup.Window.Close();
        }
    }
}
