using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace LanMediaController.UI;

/// <summary>
/// Foreground-only 4-bar spring-damped acoustic micro-equalizer.
/// Smoothly oscillates organically only while playing and in ForegroundActive tier;
/// collapses cleanly to quiet resting dots when paused or unfocused.
/// </summary>
internal sealed class AcousticWaveVisual : Canvas
{
    private const int BarCount = 4;
    private readonly System.Windows.Shapes.Rectangle[] _bars = new System.Windows.Shapes.Rectangle[BarCount];
    private readonly double[] _heights = { 3.5, 3.5, 3.5, 3.5 };
    private readonly double[] _phases = { 0.0, 1.45, 2.85, 4.15 };
    private readonly double[] _freqs = { 4.3, 5.7, 3.9, 5.1 };
    private bool _isPlaying;

    public AcousticWaveVisual()
    {
        Width = 22;
        Height = 18;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;

        for (int i = 0; i < BarCount; i++)
        {
            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = 2.6,
                Height = 3.5,
                RadiusX = 1.3,
                RadiusY = 1.3,
                Fill = OpticalTheme.Brush("#C7CED9")
            };
            SetLeft(rect, i * 6.0 + 1.0);
            SetTop(rect, (Height - 3.5) * 0.5);
            _bars[i] = rect;
            Children.Add(rect);
        }
    }

    public void SetPlaying(bool playing, bool immediateSnap)
    {
        _isPlaying = playing;
        var brush = OpticalTheme.Brush(playing ? OpticalTheme.CobaltHex : "#CBD2DD");
        for (int i = 0; i < BarCount; i++)
        {
            _bars[i].Fill = brush;
            if (immediateSnap)
            {
                _heights[i] = playing ? (7.0 + (i % 2) * 5.0) : 3.5;
                ApplyBar(i);
            }
        }
    }

    public void StepFrame(double timeSec, double dt)
    {
        double factor = 1.0 - Math.Exp(-14.0 * dt);
        for (int i = 0; i < BarCount; i++)
        {
            double target;
            if (_isPlaying)
            {
                double wave = 0.5 + 0.5 * Math.Sin(timeSec * _freqs[i] + _phases[i]);
                double harmonic = 0.5 + 0.5 * Math.Sin(timeSec * (_freqs[i] * 0.53) + _phases[i] * 1.7);
                target = 4.0 + (wave * 0.65 + harmonic * 0.35) * 12.5;
            }
            else
            {
                target = 3.5;
            }
            _heights[i] += (target - _heights[i]) * factor;
            ApplyBar(i);
        }
    }

    private void ApplyBar(int i)
    {
        double h = Math.Clamp(_heights[i], 3.0, 17.0);
        _bars[i].Height = h;
        SetTop(_bars[i], (Height - h) * 0.5);
    }
}
