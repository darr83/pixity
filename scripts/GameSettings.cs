using Godot;

namespace MillbrookGame;

/// <summary>The player's own settings (sound, display, autosave), kept in user://settings.cfg.</summary>
public sealed class GameSettings
{
    const string Path = "user://settings.cfg";
    public float Volume = 0.8f;
    public bool Music = true;
    /// <summary>Interface size; 0 picks one from the window's height.</summary>
    public float UiScale;
    public bool Fullscreen;
    /// <summary>0 low (no soft shading), 1 medium, 2 high.</summary>
    public int Quality = 2;
    /// <summary>Minutes of play between autosaves; 0 turns them off.</summary>
    public int AutosaveMinutes = 5;

    public static GameSettings Load()
    {
        var s = new GameSettings();
        var f = new ConfigFile();
        if (f.Load(Path) != Error.Ok) return s;
        s.Volume = Mathf.Clamp((float)f.GetValue("sound", "volume", s.Volume), 0, 1);
        s.Music = (bool)f.GetValue("sound", "music", s.Music);
        s.UiScale = Mathf.Clamp((float)f.GetValue("display", "ui_scale", s.UiScale), 0, 3);
        s.Fullscreen = (bool)f.GetValue("display", "fullscreen", s.Fullscreen);
        s.Quality = Mathf.Clamp((int)f.GetValue("display", "quality", s.Quality), 0, 2);
        s.AutosaveMinutes = Mathf.Clamp((int)f.GetValue("game", "autosave", s.AutosaveMinutes), 0, 60);
        return s;
    }

    public void Save()
    {
        var f = new ConfigFile();
        f.SetValue("sound", "volume", Volume); f.SetValue("sound", "music", Music);
        f.SetValue("display", "ui_scale", UiScale); f.SetValue("display", "fullscreen", Fullscreen); f.SetValue("display", "quality", Quality);
        f.SetValue("game", "autosave", AutosaveMinutes);
        f.Save(Path);
    }

    /// <summary>The interface scale to use in a window of this size.</summary>
    public float ScaleFor(Vector2 window)
    {
        // whatever was asked for, the top bar has to fit across the window
        float fits = Mathf.Max(0.6f, window.X / 1560f);
        return Mathf.Min(fits, UiScale > 0 ? UiScale : Mathf.Clamp(Mathf.Round(window.Y / 900f * 4) / 4, 1, 2.5f));
    }
}
