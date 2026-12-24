using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace NockleApp;

public sealed class Note
{
    public required string Path { get; init; }
    public string Text { get; set; } = "";
    public bool Dirty { get; set; }
    public string Title => Text.Split('\n').Select(l => l.Trim(' ', '#', '\r', '\t')).FirstOrDefault(l => l.Length > 0) ?? "New note";
}

/// <summary>Each note is a plain .md file in Data\Notes, readable without this app.</summary>
public sealed class NotesStore
{
    public List<Note> Load() =>
        [.. new DirectoryInfo(Paths.Notes).EnumerateFiles("*.md").OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new Note { Path = f.FullName, Text = File.ReadAllText(f.FullName) })];

    public Note New()
    {
        string stem = Path.Combine(Paths.Notes, Paths.Stamp(DateTime.Now)), p = stem + ".md";
        for (int i = 2; File.Exists(p); i++) p = $"{stem} ({i}).md";
        return new Note { Path = p };
    }

    /// <summary>Written beside the note and then swapped in, so a crash can't leave half a note.</summary>
    public void Save(Note n)
    {
        if (!n.Dirty) return;
        string tmp = n.Path + ".tmp";
        File.WriteAllText(tmp, n.Text);
        File.Move(tmp, n.Path, true);
        n.Dirty = false;
    }

    public void Delete(Note n)
    {
        n.Dirty = false;
        if (File.Exists(n.Path)) FileSystem.DeleteFile(n.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }
}
