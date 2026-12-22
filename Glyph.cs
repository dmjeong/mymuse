using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace MyMuse;

public sealed class Glyph : Control
{
    static readonly Dictionary<string, Geometry> Shapes = new()
    {
        ["folder"] = Geometry.Parse("M3 6q0-2 2-2h5l2 3h7q2 0 2 2v9q0 2-2 2H5q-2 0-2-2zM3 9h18"),
        ["down"] = Geometry.Parse("m6 9 6 6 6-6"),
        ["next"] = Geometry.Parse("m9 6 6 6-6 6"),
        ["search"] = Geometry.Parse("M17 10a7 7 0 1 1-14 0 7 7 0 0 1 14 0Zm-2 5 6 6"),
        ["panelL"] = Geometry.Parse("M4 3h16q1 0 1 2v14q0 2-2 2H5q-2 0-2-2V5q0-2 1-2ZM9 3v18"),
        ["panelR"] = Geometry.Parse("M4 3h16q1 0 1 2v14q0 2-2 2H5q-2 0-2-2V5q0-2 1-2Zm11 0v18"),
        ["sun"] = Geometry.Parse("M16 12a4 4 0 1 1-8 0 4 4 0 1 1 8 0ZM12 2v2m0 16v2M2 12h2m16 0h2M5 5l1 1m12 12 1 1M5 19l1-1M18 6l1-1"),
        ["moon"] = Geometry.Parse("M20 15A9 9 0 0 1 9 4a9 9 0 1 0 11 11Z"),
        ["fold"] = Geometry.Parse("M6 3h13q2 0 2 2v13M3 9q0-2 2-2h10q2 0 2 2v10q0 2-2 2H5q-2 0-2-2zM7 14h6"),
        ["chat"] = Geometry.Parse("M20 15q0 3-3 3H9l-6 3V7q0-3 3-3h11q3 0 3 3z"),
        ["help"] = Geometry.Parse("M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0ZM9 9a3 3 0 1 1 5 2q-2 1-2 3m0 3h.01"),
        ["reset"] = Geometry.Parse("M3 4v6h6M3 10a9 9 0 1 1 2 8"),
        ["split"] = Geometry.Parse("M4 3h16q1 0 1 2v14q0 2-2 2H5q-2 0-2-2V5q0-2 1-2ZM3 12h18"),
        ["copy"] = Geometry.Parse("M8 10q0-2 2-2h9q2 0 2 2v9q0 2-2 2h-9q-2 0-2-2ZM15 4q0-1-2-1H5q-2 0-2 2v8q0 2 1 2"),
        ["pin"] = Geometry.Parse("M8 3h8l-1 6 4 4v2H5v-2l4-4zM12 15v7"),
        ["compare"] = Geometry.Parse("M3 7h18l-4-4m4 14H3l4 4"),
        ["expand"] = Geometry.Parse("M3 9V3h6m6 0h6v6M3 15v6h6m6 0h6v-6"),
        ["x"] = Geometry.Parse("M6 6l12 12M6 18 18 6"),
        ["spark"] = Geometry.Parse("M10 3c1 6 2 8 8 9-6 1-7 3-8 9-1-6-2-8-8-9 6-1 7-3 8-9ZM19 2v5m-2.5-2.5h5"),
        ["history"] = Geometry.Parse("M3 4v6h6M3 10a9 9 0 1 1 2 8M12 7v5l3 2"),
        ["plus"] = Geometry.Parse("M5 12h14M12 5v14"),
        ["up"] = Geometry.Parse("M12 20V4m-7 7 7-7 7 7"),
        ["shield"] = Geometry.Parse("M12 2q5 3 8 3v6q0 7-8 11-8-4-8-11V5q3 0 8-3Zm-4 10 3 3 5-6"),
        ["branch"] = Geometry.Parse("M6 3v12m0 0a3 3 0 1 1 0 6 3 3 0 0 1 0-6ZM18 9a3 3 0 1 1 0-6 3 3 0 0 1 0 6Zm0 0q0 8-9 8"),
        ["lock"] = Geometry.Parse("M5 10h14v11H5zM8 10V7a4 4 0 1 1 8 0v3"),
        ["cpu"] = Geometry.Parse("M5 5h14v14H5zM9 9h6v6H9zM9 2v3m6-3v3m-6 14v3m6-3v3M2 9h3m-3 6h3m14-6h3m-3 6h3"),
        ["check"] = Geometry.Parse("M20 12a8 8 0 1 1-16 0 8 8 0 0 1 16 0Zm-12 0 3 3 5-6"),
        ["img"] = Geometry.Parse("M3 4h18v16H3zM3 17l5-5 4 4 5-6 4 5M10 8a1 1 0 1 1-2 0 1 1 0 0 1 2 0Z"),
        ["arr"] = Geometry.Parse("M3 12h17m-6-6 6 6-6 6"),
        ["go"] = Geometry.Parse("M6 18 18 6M7 6h11v11"),
        ["warning"] = Geometry.Parse("M12 3 2 20h20L12 3Zm0 6v5m0 3h.01"),
        ["gear"] = Geometry.Parse("M10 3h4l1 2 2 1 2-1 2 4-2 2v2l2 2-2 4-2-1-2 1-1 2h-4l-1-2-2-1-2 1-2-4 2-2v-2L3 9l2-4 2 1 2-1z M15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0"),
        ["code"] = Geometry.Parse("M7 6l-5 6 5 6M17 6l5 6-5 6M14 4l-4 16"),
        ["file"] = Geometry.Parse("M5 3h9l5 5v13H5zM14 3v6h5M9 13h6m-6 4h5"),
        ["min"] = Geometry.Parse("M4 12h16"),
        ["max"] = Geometry.Parse("M5 5h14v14H5z"),
        ["restore"] = Geometry.Parse("M8 8V4h12v12h-4M4 8h12v12H4z"),
        ["power"] = Geometry.Parse("M12 2v10M6 5a9 9 0 1 0 12 0"),
        ["more"] = Geometry.Parse("M5 11v1m7-1v1m7-1v1"),
        ["stop"] = Geometry.Parse("M6 6h12v12H6z"),
        ["arrow"] = Geometry.Parse("M5 12h14m-6-6 6 6-6 6"),
        ["text"] = Geometry.Parse("M3 6V4h18v2M12 4v16m-4 0h8"),
        ["diff"] = Geometry.Parse("M5 4h14v16H5zM9 9h6m-3-3v6m-3 4h6"),
        ["foldRight"] = Geometry.Parse("M8 5l7 7-7 7"),
        ["splitV"] = Geometry.Parse("M4 4h16v16H4zM12 4v16"),
        ["left"] = Geometry.Parse("m15 6-6 6 6 6"),
        ["trash"] = Geometry.Parse("M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15m-8 4v7m4-7v7"),
        ["tools"] = Geometry.Parse("M11 6l7 7m-9 3-4 4-2-2 4-4m6-7 5-5 3 3-5 5M3 3l4 1 14 14-3 3L4 7z"),
        ["disk"] = Geometry.Parse("M4 3h12l5 5v13H3V3zM8 3v6h8V3M8 21v-7h8v7"),
        ["edit"] = Geometry.Parse("m4 16 13-13 4 4-13 13-5 1zM14 6l4 4"),
    };

    public string Symbol
    {
        get;
        set { field = value; InvalidateVisual(); }
    } = "";
    public Glyph()
    {
        Width = Height = 17;
        IsHitTestVisible = false;
        Focusable = false;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (!Shapes.TryGetValue(Symbol, out var path)) return;
        drawingContext.PushTransform(new ScaleTransform(ActualWidth / 24, ActualHeight / 24));
        var pen = new Pen(Foreground, Symbol == "more" ? 3.5 : 1.7)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        drawingContext.DrawGeometry(Symbol == "stop" ? Foreground : null, pen, path);
        drawingContext.Pop();
    }
}
