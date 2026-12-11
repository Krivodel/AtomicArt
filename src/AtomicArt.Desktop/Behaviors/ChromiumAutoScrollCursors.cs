using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AtomicArt.Desktop.Behaviors;

internal sealed class ChromiumAutoScrollCursors : IDisposable
{
    private static readonly PixelPoint Hotspot = new(16, 16);

    private readonly Dictionary<string, Cursor> _cursors = [];

    public void Dispose()
    {
        foreach (Cursor cursor in _cursors.Values)
        {
            cursor.Dispose();
        }

        _cursors.Clear();
    }

    internal Cursor Get(Vector velocity, bool horizontal, bool vertical)
    {
        string verticalName = vertical && velocity.Y != 0d ? velocity.Y < 0d ? "north" : "south" : string.Empty;
        string horizontalName = horizontal && velocity.X != 0d ? velocity.X < 0d ? "west" : "east" : string.Empty;
        string name = (verticalName, horizontalName) switch
        {
            (not "", not "") => $"pan_{verticalName}_{horizontalName}",
            (not "", "") => $"pan_{verticalName}",
            ("", not "") => $"pan_{horizontalName}",
            _ => vertical && !horizontal ? "pan_middle_vertical"
                : horizontal && !vertical ? "pan_middle_horizontal" : "pan_middle"
        };

        if (!_cursors.TryGetValue(name, out Cursor? cursor))
        {
            using Stream stream = AssetLoader.Open(new Uri($"avares://AtomicArt/Assets/AutoScroll/{name}.png"));
            using Bitmap bitmap = new(stream);
            cursor = new Cursor(bitmap, Hotspot);
            _cursors.Add(name, cursor);
        }

        return cursor;
    }
}
