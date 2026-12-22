using System;
using System.Collections.Generic;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace FlipModel.Controls;

/// <summary>Faint drifting web of dots and threads behind the app shell. Shown in the OLED theme only.</summary>
public sealed class SpiderWebBackground : Canvas
{
    private sealed class Node
    {
        public double X;
        public double Y;
        public double VX;
        public double VY;
        public Ellipse Dot = null!;
    }

    private const int MaxLines = 420;
    private const double LinkDistance = 140;
    private const double DotSize = 2.4;
    private const double DotOpacity = 0.14;
    private const double LineOpacity = 0.07;

    private readonly List<Node> _nodes = new();
    private readonly List<Line> _lines = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Random _random = new(0x5EED1);
    private readonly SolidColorBrush _brush = new(Colors.White);

    private DateTime _lastFrame = DateTime.UtcNow;
    private bool _buildQueued;
    private bool _animate;
    /// <summary>Runs or freezes the drift. Frozen, the web stays drawn and costs no frames.
    /// Also off when Windows "Animation effects" is disabled.</summary>
    public bool Animate
    {
        get => _animate;
        set
        {
            _animate = value && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
            if (_animate && IsLoaded) { _lastFrame = DateTime.UtcNow; _timer.Start(); }
            else _timer.Stop();
        }
    }

    public SpiderWebBackground()
    {
        IsHitTestVisible = false;

        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => Animate = _animate;
        Unloaded += (_, _) => _timer.Stop();
        SizeChanged += (_, _) => QueueBuild();
    }

    private void QueueBuild()
    {
        if (_buildQueued) return;
        _buildQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _buildQueued = false;
            Build();
            // Draw the threads once so a frozen background is not just dots.
            if (!_timer.IsEnabled) { _lastFrame = DateTime.UtcNow; Tick(); }
        });
    }

    private void Build()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 48 || height < 48) return;

        Children.Clear();
        _nodes.Clear();
        _lines.Clear();

        var count = Math.Min((int)(width * height / 22000.0), 90);

        for (var i = 0; i < MaxLines; i++)
        {
            var line = new Line
            {
                Stroke = _brush,
                StrokeThickness = 1,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Opacity = 0
            };
            _lines.Add(line);
            Children.Add(line);
        }

        for (var i = 0; i < count; i++)
        {
            var angle = _random.NextDouble() * Math.PI * 2;
            var speed = 8 + _random.NextDouble() * 4;
            var dot = new Ellipse
            {
                Width = DotSize,
                Height = DotSize,
                Fill = _brush,
                Opacity = DotOpacity
            };

            var node = new Node
            {
                X = 20 + _random.NextDouble() * (width - 40),
                Y = 20 + _random.NextDouble() * (height - 40),
                VX = Math.Cos(angle) * speed,
                VY = Math.Sin(angle) * speed,
                Dot = dot
            };

            Canvas.SetLeft(dot, node.X - DotSize / 2);
            Canvas.SetTop(dot, node.Y - DotSize / 2);
            _nodes.Add(node);
            Children.Add(dot);
        }
    }

    private void Tick()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (!IsLoaded || width < 48 || height < 48 || _nodes.Count == 0)
        {
            _lastFrame = DateTime.UtcNow;
            return;
        }

        var now = DateTime.UtcNow;
        var delta = Math.Min(0.08, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;

        foreach (var node in _nodes)
        {
            node.X += node.VX * delta;
            node.Y += node.VY * delta;

            if (node.X < 16) { node.X = 16; node.VX = Math.Abs(node.VX); }
            else if (node.X > width - 16) { node.X = width - 16; node.VX = -Math.Abs(node.VX); }

            if (node.Y < 16) { node.Y = 16; node.VY = Math.Abs(node.VY); }
            else if (node.Y > height - 16) { node.Y = height - 16; node.VY = -Math.Abs(node.VY); }

            Canvas.SetLeft(node.Dot, node.X - DotSize / 2);
            Canvas.SetTop(node.Dot, node.Y - DotSize / 2);
        }

        var used = 0;

        for (var i = 0; i < _nodes.Count && used < _lines.Count; i++)
        {
            var a = _nodes[i];
            for (var j = i + 1; j < _nodes.Count && used < _lines.Count; j++)
            {
                var b = _nodes[j];
                var dx = a.X - b.X;
                var dy = a.Y - b.Y;
                var distanceSquared = dx * dx + dy * dy;
                if (distanceSquared > LinkDistance * LinkDistance) continue;

                var distance = Math.Sqrt(distanceSquared);
                var line = _lines[used++];
                line.X1 = a.X;
                line.Y1 = a.Y;
                line.X2 = b.X;
                line.Y2 = b.Y;
                line.Opacity = LineOpacity * (1.0 - distance / LinkDistance);
            }
        }

        for (var i = used; i < _lines.Count; i++) _lines[i].Opacity = 0;
    }
}
