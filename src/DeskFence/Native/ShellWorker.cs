using System.Collections.Concurrent;

namespace DeskFence.Native;

/// <summary>
/// Shell API çağrıları (SHGetFileInfo, IImageList) için tek bir arka plan STA iş parçacığı.
/// Shell bu çağrıların STA'dan ve UI dışından yapılmasını önerir; böylece UI donmaz ve
/// COM nesneleri hep aynı iş parçacığında kalır. İşler sırayla (FIFO) yürütülür.
/// </summary>
internal sealed class ShellWorker : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;

    public ShellWorker(string name)
    {
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public Task<T> InvokeAsync<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _queue.Add(() =>
            {
                try
                {
                    tcs.SetResult(func());
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            });
        }
        catch (InvalidOperationException)
        {
            tcs.SetCanceled(); // Kapatılıyor.
        }
        return tcs.Task;
    }

    private void Run()
    {
        // STA'da yönetilen bekleme COM mesajlarını pompalar; ek mesaj döngüsü gerekmez.
        foreach (Action work in _queue.GetConsumingEnumerable())
            work();
    }

    public void Dispose() => _queue.CompleteAdding();
}
