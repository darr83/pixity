using Godot;

namespace MillbrookGame.Testing;

/// <summary>
/// One screenshot of whatever the game opens on, then quit.
/// Start with: godot --path . -- --shot=/some/file.png [--zoom=5] [--yaw=0] [--demo]
/// </summary>
public partial class Shot : Node
{
    public Main Game;
    public string File;
    public int Zoom = -1, Yaw = -1;
    int _wait = 60;

    public override void _Ready()
    {
        if (File.StartsWith("user://")) File = ProjectSettings.GlobalizePath(File);
        Game.MouseHover = false;
        Game.Speed = 0;
        if (Zoom >= 0) Game.Cam.ZoomIndex = Zoom;
        if (Yaw >= 0) Game.Cam.Yaw = Yaw;
    }

    public override void _Process(double delta)
    {
        if (--_wait > 0) return;
        var dir = System.IO.Path.GetDirectoryName(File);
        if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(File);
        GD.Print($"[shot] saved {File}");
        GetTree().Quit();
    }
}
