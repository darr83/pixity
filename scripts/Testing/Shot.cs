using Godot;

namespace MillbrookGame.Testing;

/// <summary>
/// One screenshot of whatever the game opens on, then quit.
/// Start with: godot --path . -- --shot=/some/file.png [--zoom=5] [--yaw=0] [--demo] [--ui=title|new|save|load|settings|skip|zoning|roads|services|council|life|layers] [--time=hour]
/// </summary>
public partial class Shot : Node
{
    public Main Game;
    public string File;
    public int Zoom = -1, Yaw = -1;
    public string Ui = "";
    int _wait = 46;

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
        if (_wait == 40 && Ui != "") { ShowUi(); _wait = 16; }
        if (--_wait > 0) return;
        var dir = System.IO.Path.GetDirectoryName(File);
        if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(File);
        GD.Print($"[shot] saved {File}");
        GetTree().Quit();
    }

    void ShowUi()
    {
        switch (Ui)
        {
            case "title": Game.ToTitle(); break;
            case "zoning": Game.SetTool(Game.ToolList[3]); break;
            case "roads": Game.SetTool(Game.ToolList[1]); break;
            case "services": Game.SetTool(Game.ToolList[4]); break;
            case "bulldoze": Game.SetTool(Game.ToolList[5]); break;
            case "council": Game.Hud.OpenCouncil(0); break;
            case "life": Game.Hud.ToggleLife(0); break;
            default: Game.Hud.ShowForShots(Ui); break;
        }
    }
}
