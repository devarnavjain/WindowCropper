using System.Windows.Threading;
using WindowCropper.Models;

namespace WindowCropper.Services;

/// <summary>
/// Tracks and coordinates all active cropped window sessions.
/// </summary>
public sealed class CropManager : IDisposable
{
    private readonly Dictionary<IntPtr, CroppedWindowSession> _sessions = new();
    private readonly Dispatcher _dispatcher;

    public int ActiveCount => _sessions.Count;

    public event Action<int>? ActiveCountChanged;

    public CropManager(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public bool ApplyCrop(IntPtr targetHwnd, CropRect crop, bool pinByDefault = false)
    {
        if (targetHwnd == IntPtr.Zero) return false;

        if (_sessions.TryGetValue(targetHwnd, out CroppedWindowSession? existing))
        {
            existing.UpdateCrop(crop);
            return true;
        }

        var session = new CroppedWindowSession(targetHwnd, crop, _dispatcher, pinByDefault);
        session.SessionEnded += OnSessionEnded;
        _sessions[targetHwnd] = session;

        if (!session.Start())
        {
            _sessions.Remove(targetHwnd);
            return false;
        }

        ActiveCountChanged?.Invoke(_sessions.Count);
        return true;
    }

    public void RestoreAll()
    {
        foreach (CroppedWindowSession session in _sessions.Values.ToList())
        {
            session.Dispose();
        }
        _sessions.Clear();
        ActiveCountChanged?.Invoke(0);
    }

    private void OnSessionEnded(CroppedWindowSession session)
    {
        session.SessionEnded -= OnSessionEnded;
        _sessions.Remove(session.TargetHwnd);
        ActiveCountChanged?.Invoke(_sessions.Count);
    }

    public void Dispose()
    {
        RestoreAll();
    }
}
