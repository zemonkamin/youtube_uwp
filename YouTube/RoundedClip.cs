using System;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // Rounds the corners of live content. Windows 10 Mobile clips only to rectangles and a Border
    // does not cut its child, so turned rectangles inside each other take the corners away: each
    // one cuts all four, and three of them follow the arc to a fraction of a pixel.
    internal sealed class RoundedClip
    {
        private static readonly double[] Angles = { 22.5, 45, 67.5 };
        private readonly Grid[] _turned = new Grid[Angles.Length];

        public RoundedClip()
        {
            Content = new Grid();
            UIElement inner = Content;
            for (var i = Angles.Length - 1; i >= 0; i--)
            {
                _turned[i] = new Grid();
                _turned[i].Children.Add(inner);
                inner = _turned[i];
            }
            Root = new Grid();
            Root.Children.Add(inner);
        }

        public Grid Root { get; private set; }
        public Grid Content { get; private set; }

        public void SetSize(double width, double height, double radius)
        {
            var before = 0.0;
            for (var i = 0; i < Angles.Length; i++)
            {
                var angle = Angles[i] * Math.PI / 180;
                // How far the side which touches the arc is from the centre.
                var x = (width / 2 - radius) * Math.Cos(angle) + (height / 2 - radius) * Math.Sin(angle) + radius;
                var y = (width / 2 - radius) * Math.Sin(angle) + (height / 2 - radius) * Math.Cos(angle) + radius;
                Set(_turned[i], width, height, Angles[i] - before);
                _turned[i].Clip = new RectangleGeometry { Rect = new Rect(width / 2 - x, height / 2 - y, x * 2, y * 2) };
                before = Angles[i];
            }
            Set(Content, width, height, -before);
            Content.Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };
            Root.Width = width;
            Root.Height = height;
        }

        private static void Set(Grid grid, double width, double height, double angle)
        {
            grid.Width = width;
            grid.Height = height;
            grid.RenderTransformOrigin = new Point(0.5, 0.5);
            grid.RenderTransform = new RotateTransform { Angle = angle };
        }
    }
}
