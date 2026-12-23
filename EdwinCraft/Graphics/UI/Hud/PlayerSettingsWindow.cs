using EdwinCraft.Core.Settings;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Debug window with speed, mouse and field of view.</summary>
internal sealed class PlayerSettingsWindow(GameSettings settings) : IUiElement
{
    public void Draw(Context ctx)
    {
        new Egui.Containers.Window("PlayerSettings")
            .Resizable((false, false))
            .Show(ctx, ui =>
            {
                ui.Heading(T("settings.player"));
                float speed = settings.PlayerMoveSpeed;
                if (ui.Add(new Egui.Widgets.Slider<float>(ref speed, 1f, 100f).Text(T("settings.player_speed"))).Changed)
                {
                    settings.SetPlayerMoveSpeed(speed);
                }
            
                float sensitivity = settings.MouseSensitivity;
                if (ui.Add(new Egui.Widgets.Slider<float>(ref sensitivity, 0.01f, 1f).Text(T("settings.mouse_sensitivity"))).Changed)
                {
                    settings.SetMouseSensitivity(sensitivity);
                }

                float fov = settings.FieldOfView;
                if (ui.Add(new Egui.Widgets.Slider<float>(ref fov, GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView).Text(T("settings.fov"))).Changed)
                {
                    settings.SetFieldOfView(fov);
                }

                bool invert = settings.InvertMouseY;
                if (ui.Checkbox(ref invert, T("settings.invert_mouse_y")).Changed) settings.InvertMouseY = invert;

                bool hunger = settings.Hunger;
                if (ui.Checkbox(ref hunger, T("settings.hunger")).Changed) settings.Hunger = hunger;
            });
    }
}
