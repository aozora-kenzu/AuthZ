using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace AuthZ.Core.SystemServices;

// Penjaga single-instance berbasis named Mutex per lokasi folder portabel + Named Pipe aktivasi
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly string _pipeName;
    private Mutex? _mutex;
    private CancellationTokenSource? _listenerCts;
    private bool _disposed;

    public bool IsPrimaryInstance { get; private set; }

    public event Action? ActivationRequested;

    public SingleInstanceGuard(string appDirectory)
    {
        var normalized = Path.GetFullPath(appDirectory).TrimEnd('\\', '/').ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
        var mutexName = $"Local\\AuthZ_Portable_{hash}";
        _pipeName = $"AuthZ_Activate_{hash}";

        try
        {
            _mutex = new Mutex(initiallyOwned: true, name: mutexName, createdNew: out var createdNew);
            IsPrimaryInstance = createdNew;
            if (createdNew)
            {
                StartActivationListener();
            }
        }
        catch
        {
            IsPrimaryInstance = true;
        }
    }

    public void NotifyExistingInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(timeout: 1200);
            var payload = Encoding.UTF8.GetBytes("ACTIVATE\n");
            client.Write(payload, 0, payload.Length);
            client.Flush();
        }
        catch
        {
            // Abaikan bila instance utama sedang menutup atau sibuk
        }
    }

    // Dipanggil sebelum proses update & restart agar instance baru tidak terblokir mutex lama
    public void ReleaseForRestart()
    {
        StopListener();
        ReleaseMutexInternal();
    }

    private void StartActivationListener()
    {
        _listenerCts = new CancellationTokenSource();
        var ct = _listenerCts.Token;

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.In,
                        maxNumberOfServerInstances: 1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (string.Equals(line, "ACTIVATE", StringComparison.OrdinalIgnoreCase))
                    {
                        ActivationRequested?.Invoke();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    try
                    {
                        await Task.Delay(300, ct).ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
        }, ct);
    }

    private void StopListener()
    {
        try
        {
            _listenerCts?.Cancel();
            _listenerCts?.Dispose();
            _listenerCts = null;
        }
        catch { }
    }

    private void ReleaseMutexInternal()
    {
        if (_mutex is null)
        {
            return;
        }

        try
        {
            if (IsPrimaryInstance)
            {
                _mutex.ReleaseMutex();
            }
        }
        catch { }

        try
        {
            _mutex.Dispose();
        }
        catch { }

        _mutex = null;
        IsPrimaryInstance = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopListener();
        ReleaseMutexInternal();
    }
}
