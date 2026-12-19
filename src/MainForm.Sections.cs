namespace DeskInfo;

/// <summary>
/// The order of the sections (Claude, ChatGPT, Asana, GitHub, syncthing, Programs). Dragging a section's title
/// up or down moves the section; a line shows where it will go. The order is saved right away and restored
/// at the next start.
/// </summary>
public sealed partial class MainForm
{
    /// <param name="Gap">Logical space above the section when it is not the first one.</param>
    /// <param name="Hidden">Never shown (e.g. syncthing when it is not installed); skipped for gaps and drop places.</param>
    private sealed record Section(Control Control, Control Handle, int Gap, bool Hidden = false)
    {
        public string Name => Control.Name;
    }

    private readonly List<Section> _sections;
    private readonly Panel _dropLine = new() { Name = "dropLine", Visible = false };
    private Section? _dragSection;
    private Point _dragStart;
    private bool _dragging;
    private int _dropIndex = -1;

    /// <summary>The saved names first, in their saved order; sections it does not name keep their default order after them.</summary>
    private static List<Section> OrderSections(List<Section> defaults, IReadOnlyList<string> saved)
    {
        var ordered = saved
            .Select(name => defaults.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            .OfType<Section>().Distinct().ToList();
        ordered.AddRange(defaults.Except(ordered));
        return ordered;
    }

    /// <summary>The first shown section gets no space above it, the others their own gap. Part of ApplyScale.</summary>
    private void ApplySectionGaps()
    {
        bool first = true;
        foreach (var section in _sections)
        {
            section.Control.Margin = section.Control.Margin with { Top = first ? 0 : S(section.Gap) };
            if (!section.Hidden) first = false;
        }
    }

    private void SetUpSectionDrag(Section section)
    {
        var handle = section.Handle;
        handle.Cursor = Cursors.SizeAll;
        handle.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            _dragSection = section;
            _dragStart = Cursor.Position;
            _dragging = false;
        };
        handle.MouseMove += (_, _) =>
        {
            if (_dragSection != section || (MouseButtons & MouseButtons.Left) == 0) return;
            var p = Cursor.Position;
            var drag = SystemInformation.DragSize;
            if (!_dragging && Math.Abs(p.X - _dragStart.X) <= drag.Width / 2 && Math.Abs(p.Y - _dragStart.Y) <= drag.Height / 2) return;
            _dragging = true;
            ShowDropLine(_root.PointToClient(p).Y);
        };
        handle.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || _dragSection != section) return;
            if (_dragging && _dropIndex >= 0) MoveSection(section, _dropIndex);
            EndSectionDrag();
        };
        // Capture taken away while the button is still down (e.g. Alt+Tab): cancel.
        handle.MouseCaptureChanged += (_, _) =>
        {
            if (_dragSection == section && !handle.Capture && (MouseButtons & MouseButtons.Left) != 0) EndSectionDrag();
        };
    }

    private void EndSectionDrag()
    {
        _dragSection = null;
        _dragging = false;
        _dropIndex = -1;
        _dropLine.Hide();
    }

    /// <summary>Finds where the section would be inserted for a cursor at <paramref name="y"/> (root coordinates) and draws the line there.</summary>
    private void ShowDropLine(int y)
    {
        var shown = _sections.Where(s => !s.Hidden).ToList();
        int after = shown.FindLastIndex(s => y > s.Control.Top + s.Control.Height / 2); // -1: above the first one
        Section? previous = after >= 0 ? shown[after] : null;
        Section? next = after + 1 < shown.Count ? shown[after + 1] : null;
        _dropIndex = next is null ? _sections.Count : _sections.IndexOf(next);

        int lineY = (previous, next) switch
        {
            (null, not null) => next.Control.Top - S(5),
            (not null, null) => previous.Control.Bottom + S(5),
            _ => (previous!.Control.Bottom + next!.Control.Top) / 2,
        };
        int height = Math.Max(2, S(2));
        _dropLine.BackColor = Theme.Link;
        _dropLine.Bounds = new Rectangle(
            _root.Left + _root.Padding.Left, _root.Top + Math.Max(0, lineY - height / 2),
            _root.ClientSize.Width - _root.Padding.Horizontal, height);
        _dropLine.Show();
        _dropLine.BringToFront();
    }

    /// <summary>Moves the section in front of the one at <paramref name="index"/> (or to the end), then saves the order.</summary>
    private void MoveSection(Section section, int index)
    {
        int old = _sections.IndexOf(section);
        if (index == old || index == old + 1) return; // dropped where it already is
        _sections.RemoveAt(old);
        _sections.Insert(index > old ? index - 1 : index, section);

        _root.SuspendLayout();
        for (int i = 0; i < _sections.Count; i++) _root.SetRow(_sections[i].Control, i);
        ApplySectionGaps();
        _root.ResumeLayout(true);
        FitToContent();

        _settings.SectionOrder = _sections.Select(s => s.Name).ToList();
        if (!_offline) _settings.Save(); // right away, like the collapsed panels
    }
}
