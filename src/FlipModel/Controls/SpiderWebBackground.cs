using System;
using System.Collections.Generic;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Color = Windows.UI.Color;

namespace FlipModel.Controls;

/// <summary>
/// Slow drifting web of thin threads drawn behind the app shell.
/// Dark theme paints pure OLED black with white threads; light theme
/// paints a soft gray-white surface with smoke-gray threads.
/// </summary>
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

    private readonly List<Node> _nodes = new();
    private readonly List<Line> _lines = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Random _random = new(0x5EED1);

    private DateTime _lastFrame = DateTime.UtcNow;
    private double _time;
    private double _threshold = 180;
    private bool _dark = true;
    private bool _buildQueued;
    private bool _animate = true;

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

    private SolidColorBrush _lineBrush = new(Colors.White);
    private SolidColorBrush _dotBrush = new(Colors.White);
    private double _lineBase = 0.16;
    private double _dotBase = 0.55;

    public SpiderWebBackground()
    {
        IsHitTestVisible = false;
        Background = new SolidColorBrush(Colors.Black);

        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => Animate = _animate;
        Unloaded += (_, _) => _timer.Stop();
        SizeChanged += (_, _) => QueueBuild();
    }

    /// <summary>Switch the web palette between OLED black and gray-white.</summary>
    public void SetTheme(bool dark)
    {
        _dark = dark;
        Background = new SolidColorBrush(dark
            ? Colors.Black
            : Color.FromArgb(255, 246, 246, 248));
        _lineBrush = new SolidColorBrush(dark
            ? Colors.White
            : Color.FromArgb(255, 38, 38, 44));
        _dotBrush = new SolidColorBrush(dark
            ? Colors.White
            : Color.FromArgb(255, 38, 38, 44));
        _lineBase = dark ? 0.16 : 0.14;
        _dotBase = dark ? 0.55 : 0.42;

        foreach (var line in _lines) line.Stroke = _lineBrush;
        foreach (var node in _nodes)
        {
            node.Dot.Fill = _dotBrush;
            node.Dot.Opacity = _dotBase;
        }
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

        var count = Math.Clamp((int)(width * height / 15000.0), 42, 78);
        _threshold = Math.Clamp(Math.Min(width, height) * 0.22, 130, 220);

        for (var i = 0; i < MaxLines; i++)
        {
            var line = new Line
            {
                Stroke = _lineBrush,
                StrokeThickness = 0.8,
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
            var speed = 6 + _random.NextDouble() * 12;
            var size = 1.6 + _random.NextDouble() * 1.6;
            var dot = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = _dotBrush,
                Opacity = _dotBase * (0.55 + _random.NextDouble() * 0.45)
            };

            var node = new Node
            {
                X = 20 + _random.NextDouble() * (width - 40),
                Y = 20 + _random.NextDouble() * (height - 40),
                VX = Math.Cos(angle) * speed,
                VY = Math.Sin(angle) * speed,
                Dot = dot
            };

            Canvas.SetLeft(dot, node.X - size / 2);
            Canvas.SetTop(dot, node.Y - size / 2);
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
        _time += delta;

        foreach (var node in _nodes)
        {
            node.X += node.VX * delta;
            node.Y += node.VY * delta;

            if (node.X < 16) { node.X = 16; node.VX = Math.Abs(node.VX); }
            else if (node.X > width - 16) { node.X = width - 16; node.VX = -Math.Abs(node.VX); }

            if (node.Y < 16) { node.Y = 16; node.VY = Math.Abs(node.VY); }
            else if (node.Y > height - 16) { node.Y = height - 16; node.VY = -Math.Abs(node.VY); }

            Canvas.SetLeft(node.Dot, node.X - node.Dot.Width / 2);
            Canvas.SetTop(node.Dot, node.Y - node.Dot.Height / 2);
        }

        var pulse = 0.9 + 0.1 * Math.Sin(_time * 0.55);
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
                if (distanceSquared > _threshold * _threshold) continue;

                var distance = Math.Sqrt(distanceSquared);
                var line = _lines[used++];
                line.X1 = a.X;
                line.Y1 = a.Y;
                line.X2 = b.X;
                line.Y2 = b.Y;
                line.Opacity = Math.Max(0.012, _lineBase * pulse * (1.0 - distance / _threshold));
            }
        }

        for (var i = used; i < _lines.Count; i++) _lines[i].Opacity = 0;
    }
}
