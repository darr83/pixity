using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Millbrook;

namespace MillbrookGame;

/// <summary>What the load screen shows about a save, kept in a small file beside it.</summary>
public sealed class SaveInfo
{
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    public int People { get; set; }
    public double Funds { get; set; }
    public string GameDate { get; set; } = "";
    public DateTime Saved { get; set; }
    public bool Auto { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string File { get; set; } = "";
}

/// <summary>Named saves in user://saves, with three rolling autosaves. The single save of earlier versions still shows up.</summary>
public static class SaveSlots
{
    public static string Folder => ProjectSettings.GlobalizePath("user://saves");
    static string OldSave => ProjectSettings.GlobalizePath("user://millbrook.sav");
    const int AutoSlots = 3;
    static Task _writing = Task.CompletedTask;
    /// <summary>Set by a background write that went wrong; the game shows it and clears it.</summary>
    public static volatile string Problem;

    static string FileFor(string name)
    {
        var clean = new string(name.Trim().Select(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : '_').ToArray());
        return System.IO.Path.Combine(Folder, (clean.Length == 0 ? "Millbrook" : clean) + ".sav");
    }

    public static bool Exists(string name) => System.IO.File.Exists(FileFor(name));

    static SaveInfo Describe(City c, string name, bool auto) => new()
    {
        Name = name, Auto = auto, People = c.Pop.Count, Funds = c.Council.Funds, Title = c.Milestones.TitleFor(c.Pop.Count),
        GameDate = Millbrook.Core.GameClock.Epoch.AddSeconds(c.Clock.Seconds).ToString("d MMMM yyyy"), Saved = DateTime.Now,
    };

    /// <summary>The city as it would be written to disk, kept in memory.</summary>
    public static byte[] Snapshot(City c)
    {
        using var ms = new System.IO.MemoryStream();
        Millbrook.Save.SaveGame.Save(c, ms);
        return ms.ToArray();
    }

    /// <summary>Takes a copy of the city now and writes it out in the background, so play doesn't stop for the disk.</summary>
    public static void Save(City c, string name, bool auto = false, byte[] data = null)
    {
        data ??= Snapshot(c);
        var info = Describe(c, name, auto);
        var file = FileFor(name);
        _writing = _writing.ContinueWith(_ =>
        {
            try
            {
                System.IO.Directory.CreateDirectory(Folder);
                // write beside the old file and swap, so a crash can't leave half a save
                System.IO.File.WriteAllBytes(file + ".new", data);
                System.IO.File.Move(file + ".new", file, true);
                System.IO.File.WriteAllText(file + ".json", JsonSerializer.Serialize(info));
            }
            catch (Exception e) { Problem = $"Couldn't save \"{name}\": {e.Message}"; }
        });
    }

    public static void Autosave(City c, byte[] data = null)
    {
        var used = All().Where(s => s.Auto).ToDictionary(s => s.Name, s => s.Saved);
        var name = Enumerable.Range(1, AutoSlots).Select(i => $"Autosave {i}").OrderBy(n => used.TryGetValue(n, out var t) ? t : DateTime.MinValue).First();
        Save(c, name, true, data);
    }

    public static void Finish() => _writing.Wait();

    public static List<SaveInfo> All()
    {
        Finish();
        var res = new List<SaveInfo>();
        if (System.IO.Directory.Exists(Folder))
            foreach (var f in System.IO.Directory.GetFiles(Folder, "*.sav"))
            {
                SaveInfo info = null;
                try { if (System.IO.File.Exists(f + ".json")) info = JsonSerializer.Deserialize<SaveInfo>(System.IO.File.ReadAllText(f + ".json")); }
                catch (Exception e) when (e is JsonException or System.IO.IOException) { }
                info ??= new SaveInfo { Name = System.IO.Path.GetFileNameWithoutExtension(f), Saved = System.IO.File.GetLastWriteTime(f) };
                info.File = f;
                res.Add(info);
            }
        if (System.IO.File.Exists(OldSave)) res.Add(new SaveInfo { Name = "Saved game (earlier version)", Saved = System.IO.File.GetLastWriteTime(OldSave), File = OldSave });
        return res.OrderByDescending(s => s.Saved).ToList();
    }

    public static City Load(SaveInfo s) { Finish(); return Millbrook.Save.SaveGame.Load(s.File); }

    public static void Delete(SaveInfo s)
    {
        Finish();
        System.IO.File.Delete(s.File);
        if (System.IO.File.Exists(s.File + ".json")) System.IO.File.Delete(s.File + ".json");
    }
}
