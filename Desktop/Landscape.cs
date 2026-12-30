using System.Windows;
using System.Windows.Media;
namespace Desktop;

static class Landscape
{
    public static ImageSource Draw(string id)
    {
        var drawing = new DrawingGroup();
        using (var d = drawing.Open())
        {
            Color C(string s) => (Color)ColorConverter.ConvertFromString("#" + s);
            SolidColorBrush B(string s) => new(C(s));
            var sky = id switch
            {
                "summit" => "EF985C",
                "tools" => "B798FF",
                _ => "33DCEF"
            };
            var glow = new RadialGradientBrush(C(sky), C("0B1935")) { Center = new(.68, .56), GradientOrigin = new(.68, .56), RadiusX = .63, RadiusY = .8 };
            d.DrawRectangle(glow, null, new Rect(0, 0, 1200, 680));
            var rand = new Random(55);
            for (int i = 0; i < 230; i++)
                d.DrawEllipse(B("89FFFFFF"), null, new Point(rand.Next(1200), rand.Next(360)), 1, 1);
            for (int i = 10; i > 0; i--)
                d.DrawEllipse(null, new Pen(B("0DFFFFFF"), i * 4), new Point(810, 329), 183, 206);
            d.DrawEllipse(new LinearGradientBrush(C("101635"), C(sky), 90), new Pen(B("D9FFFF"), 4), new Point(810, 329), 183, 206);
            d.DrawEllipse(null, new Pen(B("8FFFFFFF"), 1), new Point(810, 329), 195, 220);
            for (int i = 0; i < 3; i++)
            {
                var shape = new StreamGeometry();
                using (var g = shape.Open())
                {
                    g.BeginFigure(new(0, 680), true, true);
                    for (int x = 0; x <= 1200; x += 8)
                    {
                        double y = 310 + 85 * i + Math.Sin(x * .014 + 2 * i) * 51 + Math.Sin(x * .035) * 17 + rand.Next(17) + 108 * Math.Exp(-Math.Pow((x - 800) / 185d, 2));
                        g.LineTo(new(x, y), true, false);
                    }
                    g.LineTo(new(1200, 680), true, false);
                }
                d.DrawGeometry(B(new[] { "B7325871", "E01A364D", "101F35" }[i]), null, shape);
            }
            for (int i = 0; i < 190; i++)
            {
                double x = rand.Next(1200), y = 560 + rand.Next(80), h = rand.Next(24, 128);
                var tree = new StreamGeometry();
                using (var g = tree.Open())
                {
                    g.BeginFigure(new(x, y - h), true, true);
                    g.LineTo(new(x - h * .16, y), true, false);
                    g.LineTo(new(x + h * .16, y), true, false);
                }
                d.DrawGeometry(B("071427"), null, tree);
            }
        }
        drawing.Freeze();
        return new DrawingImage(drawing);
    }
}
