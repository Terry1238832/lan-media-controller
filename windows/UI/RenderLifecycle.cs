using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace LanMediaController.UI;

public enum RenderTier
{
    /// <summary>Window hidden to tray or minimized: 0 animations, visual deck unmounted.</summary>
    SuspendedHidden,
    /// <summary>Window visible on screen but unfocused: 0 continuous 60fps animations, static updates only.</summary>
    VisibleInactive,
    /// <summary>Window visible and active in foreground: full 60fps damped physics & optical motion.</summary>
    ForegroundActive
}

/// <summary>
/// Strict foreground-only 60fps animation & visual lifecycle coordinator.
/// Detaches CompositionTarget.Rendering immediately when unfocused, minimized, or hidden to tray,
/// guaranteeing zero background GPU/CPU frame loops.
/// </summary>
public sealed class ForegroundMotionHost : IDisposable
{
    private readonly Window _window;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Action<double, double>> _frameListeners = new();

    private RenderTier _tier = RenderTier.SuspendedHidden;
    private bool _renderingHooked;
    private double _lastTimeSec;
    private bool _disposed;

    public RenderTier CurrentTier => _tier;
    public event Action<RenderTier>? TierChanged;

    public ForegroundMotionHost(Window window)
    {
        _window = window;
        _window.Activated += OnWindowStateOrFocusChanged;
        _window.Deactivated += OnWindowStateOrFocusChanged;
        _window.StateChanged += OnWindowStateOrFocusChanged;
        _window.IsVisibleChanged += OnIsVisibleChanged;
        EvaluateTier();
    }

    public void RegisterFrameListener(Action<double, double> listener)
    {
        if (!_frameListeners.Contains(listener))
            _frameListeners.Add(listener);
        SyncRenderingHook();
    }

    public void UnregisterFrameListener(Action<double, double> listener)
    {
        _frameListeners.Remove(listener);
        SyncRenderingHook();
    }

    public void ClearListeners()
    {
        _frameListeners.Clear();
        SyncRenderingHook();
    }

    public void RefreshTier() => EvaluateTier();

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => EvaluateTier();

    private void OnWindowStateOrFocusChanged(object? sender, EventArgs e) => EvaluateTier();

    private void EvaluateTier()
    {
        if (_disposed) return;

        RenderTier next;
        if (!_window.IsVisible || _window.WindowState == WindowState.Minimized)
        {
            next = RenderTier.SuspendedHidden;
        }
        else if (_window.IsActive)
        {
            next = RenderTier.ForegroundActive;
        }
        else
        {
            next = RenderTier.VisibleInactive;
        }

        if (next == _tier) return;
        _tier = next;
        SyncRenderingHook();
        TierChanged?.Invoke(_tier);
    }

    private void SyncRenderingHook()
    {
        bool shouldRun = !_disposed && _tier == RenderTier.ForegroundActive && _frameListeners.Count > 0;
        if (shouldRun && !_renderingHooked)
        {
            _lastTimeSec = _clock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += OnCompositionRendering;
            _renderingHooked = true;
        }
        else if (!shouldRun && _renderingHooked)
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
            _renderingHooked = false;
        }
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        if (_disposed || _tier != RenderTier.ForegroundActive)
        {
            SyncRenderingHook();
            return;
        }

        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTimeSec, 0.001, 0.05);
        _lastTimeSec = now;

        for (int i = 0; i < _frameListeners.Count; i++)
        {
            _frameListeners[i](now, dt);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_renderingHooked)
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
            _renderingHooked = false;
        }
        _frameListeners.Clear();
        _window.Activated -= OnWindowStateOrFocusChanged;
        _window.Deactivated -= OnWindowStateOrFocusChanged;
        _window.StateChanged -= OnWindowStateOrFocusChanged;
        _window.IsVisibleChanged -= OnIsVisibleChanged;
    }
}
