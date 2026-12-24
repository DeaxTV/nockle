using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NockleApp;

/// <summary>Notes: a wall of coloured cards, and one full sheet for writing.</summary>
public partial class NotchWindow
{
    readonly NotesStore _notes = new();
    List<Note> _noteList = [];
    Note? _note; // the one on the sheet, or null while the wall is showing

    static readonly (Color, Color)[] Papers =
    [
        (Color.FromRgb(0x4A, 0x36, 0x1C), Color.FromRgb(0x30, 0x24, 0x15)), // amber
        (Color.FromRgb(0x1E, 0x3A, 0x52), Color.FromRgb(0x15, 0x26, 0x36)), // blue
        (Color.FromRgb(0x23, 0x42, 0x30), Color.FromRgb(0x18, 0x2B, 0x20)), // green
        (Color.FromRgb(0x4C, 0x27, 0x3A), Color.FromRgb(0x31, 0x1A, 0x27)), // rose
        (Color.FromRgb(0x36, 0x2C, 0x5C), Color.FromRgb(0x24, 0x1D, 0x3C)), // violet
    ];

    /// <summary>The colour comes from the file name, so a note keeps it for life.</summary>
    static Brush Tint(Note n)
    {
        int h = 0;
        foreach (char c in Path.GetFileNameWithoutExtension(n.Path)) h = unchecked(h * 31 + c);
        var (a, b) = Papers[(h & 0x7FFFFFFF) % Papers.Length];
        return new LinearGradientBrush(a, b, 60);
    }

    internal void LoadNotes()
    {
        SaveNote();
        _noteList = _notes.Load();
        if (_note != null && _noteList.FirstOrDefault(n => n.Path == _note.Path) is { } same) _note = same;
        if (_note == null) ShowWall(); else ShowSheet();
    }

    void ShowWall()
    {
        _note = null;
        Show(NoteSheet, false);
        Show(NoteWall, true);
        NoteCards.Children.Clear();
        var plus = NoteTile(new TextBlock { Text = "\uE710", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 22, Foreground = (Brush)FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, (Brush)FindResource("CardHover"));
        plus.ToolTip = "New note";
        plus.MouseLeftButtonUp += (s, e) => NewNote(s, e);
        NoteCards.Children.Add(plus);
        foreach (var n in _noteList)
        {
            var tile = NoteTile(NoteFace(n, 2), Tint(n));
            tile.MouseLeftButtonUp += (_, _) => OpenNote(n);
            NoteCards.Children.Add(tile);
        }
    }

    static Border NoteTile(UIElement inside, Brush paper)
    {
        var t = new Border { CornerRadius = new CornerRadius(15), Background = paper, Child = inside, Cursor = Cursors.Hand };
        Motion.SetPress(t, true);
        return t;
    }

    static UIElement NoteFace(Note n, int lines)
    {
        var (title, body) = Split(n.Text);
        if (title.Trim().Length == 0) (title, body) = (n.Title, body.Replace(n.Title, "").Trim());
        var face = new StackPanel { Margin = new Thickness(14, 12, 12, 8), Children = { new TextBlock { Text = title.Trim(' ', '#'), FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis } } };
        if (body.Trim().Length > 0) face.Children.Add(new TextBlock { Text = body.Trim(), FontSize = 12, Opacity = 0.7, LineHeight = 17, MaxHeight = 17 * lines, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis });
        return face;
    }

    static (string Title, string Body) Split(string text)
    {
        text = text.Replace("\r\n", "\n");
        int nl = text.IndexOf('\n');
        return nl < 0 ? (text, "") : (text[..nl], text[(nl + 1)..]);
    }

    void OpenNote(Note n)
    {
        _note = n;
        ShowSheet();
        Motion.Enter(NoteSheet, 0, 18);
    }

    void ShowSheet()
    {
        _loadingNote = true;
        NoteSheet.Background = Tint(_note!);
        var (title, body) = Split(_note!.Text);
        if (TitleBox.Text != title) TitleBox.Text = title;
        if (Editor.Text.Replace("\r\n", "\n") != body) Editor.Text = body;
        ShowHints();
        Show(NoteWall, false);
        Show(NoteSheet, true);
        _loadingNote = false;
    }

    void ShowHints() { Show(TitleHint, TitleBox.Text.Length == 0); Show(NoteHint, Editor.Text.Length == 0); }

    void NoteEdited(object sender, TextChangedEventArgs e)
    {
        if (_loadingNote || _note is null) return;
        string body = Editor.Text.Replace("\r\n", "\n");
        _note.Text = body.Length == 0 ? TitleBox.Text : TitleBox.Text + "\n" + body;
        _note.Dirty = true;
        ShowHints();
        _saveNote.Stop();
        _saveNote.Start();
    }

    void SaveNote()
    {
        _saveNote.Stop();
        if (_note is not { Dirty: true }) return;
        try { _notes.Save(_note); }
        catch (Exception ex) { Fail("Couldn't save this note", ex); }
    }

    void NewNote(object sender, RoutedEventArgs e)
    {
        SaveNote();
        var n = _notes.New();
        _noteList.Insert(0, n);
        OpenNote(n);
        FocusBox(TitleBox, e);
    }

    void BackToNotes(object sender, RoutedEventArgs e)
    {
        SaveNote();
        _note = null;
        Keyboard.ClearFocus();
        LoadNotes();
        Motion.Enter(NoteWall, 0, -14);
    }

    void DeleteNote(object sender, RoutedEventArgs e) => Try("Couldn't delete it", () =>
    {
        _saveNote.Stop();
        if (_note != null) _notes.Delete(_note);
        BackToNotes(sender, e);
        Say("Moved to the Recycle Bin");
    });

    void TitleKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Down)) return;
        e.Handled = true;
        Editor.Focus();
    }

    /// <summary>The notch normally never takes focus. Typing is the exception, and closing gives it back.</summary>
    void FocusBox(object sender, RoutedEventArgs e)
    {
        IntPtr front = Native.GetForegroundWindow();
        if (front != _hwnd)
        {
            _previousApp = front;
            Native.TakeFocus(_hwnd);
        }
        ((TextBox)sender).Focus();
    }
}
