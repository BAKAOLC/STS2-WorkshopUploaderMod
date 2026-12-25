using Steamworks;

namespace STS2WorkshopUploader.Cli;

internal sealed class SteamSession : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _callbacksThread;
    private readonly ManualResetEventSlim _stopped = new(false);
    private bool _disposed;

    private SteamSession()
    {
        _callbacksThread = new Thread(RunCallbacksLoop)
        {
            Name = "SteamCallbacksPump",
            IsBackground = true
        };
        _callbacksThread.Start();
    }

    public CancellationToken CancellationToken => _cts.Token;

    public static SteamSession Initialize(uint appId)
    {
        var appIdText = appId.ToString();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SteamAppId")))
            Environment.SetEnvironmentVariable("SteamAppId", appIdText);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SteamGameId")))
            Environment.SetEnvironmentVariable("SteamGameId", appIdText);

        var result = SteamAPI.InitEx(out var errorMessage);
        if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
        {
            var detail = string.IsNullOrWhiteSpace(errorMessage) ? result.ToString() : $"{result}: {errorMessage}";
            throw new InvalidOperationException(
                $"Steam initialization failed ({detail}). Make sure the Steam client is running and signed in.");
        }

        return new SteamSession();
    }

    private void RunCallbacksLoop()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                SteamAPI.RunCallbacks();
                if (_cts.Token.WaitHandle.WaitOne(50))
                    break;
            }
        }
        finally
        {
            _stopped.Set();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cts.Cancel();
        try
        {
            if (Environment.CurrentManagedThreadId != _callbacksThread.ManagedThreadId)
                _stopped.Wait(TimeSpan.FromSeconds(5));
        }
        finally
        {
            SteamAPI.Shutdown();
            _stopped.Dispose();
            _cts.Dispose();
        }
    }
}
