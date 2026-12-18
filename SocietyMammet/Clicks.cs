using Dalamud.Bindings.ImGui;

namespace SocietyMammet;

/// <summary>Clicks on plain text items, told apart from dragging the window by them.</summary>
public static class Clicks
{
    /// <summary>
    /// True on the frame the button is released over the last item, when the press also started on it and the mouse
    /// didn't move past the drag threshold in between. Pressing a row to drag the widget is therefore not a click.
    /// </summary>
    public static bool Clicked(ImGuiMouseButton button)
    {
        if (!ImGui.IsItemHovered() || !ImGui.IsMouseReleased(button))
            return false;
        // Still set on the release frame; zero unless the mouse went past the threshold at any point since the press.
        var drag = ImGui.GetMouseDragDelta(button);
        if (drag.X != 0 || drag.Y != 0)
            return false;
        var at = ImGui.GetIO().MouseClickedPos[(int)button];
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        return at.X >= min.X && at.X <= max.X && at.Y >= min.Y && at.Y <= max.Y;
    }
}
