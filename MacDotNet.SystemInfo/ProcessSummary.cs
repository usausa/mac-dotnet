namespace MacDotNet.SystemInfo;

using System.Buffers;

using static MacDotNet.SystemInfo.NativeMethods;

public sealed class ProcessSummary : IDisposable
{
    private bool disposed;

    public DateTime UpdateAt { get; private set; }

    public int ProcessCount { get; private set; }

    public int ThreadCount { get; private set; }

    //--------------------------------------------------------------------------------
    // Constructor
    //--------------------------------------------------------------------------------

    private ProcessSummary()
    {
        Update();
    }

    internal static ProcessSummary Create() => new();

    public void Dispose()
    {
        disposed = true;
    }

    //--------------------------------------------------------------------------------
    // Update
    //--------------------------------------------------------------------------------

    public unsafe bool Update()
    {
        ObjectDisposedException.ThrowIf(disposed, this);

        var bufferSize = proc_listpids(PROC_ALL_PIDS, 0, null, 0);
        if (bufferSize <= 0)
        {
            return false;
        }

        var pidCount = bufferSize / sizeof(int);
        var pids = ArrayPool<int>.Shared.Rent(pidCount);
        pids.AsSpan().Clear();

        try
        {
            fixed (int* pidPtr = pids)
            {
                var actualSize = proc_listpids(PROC_ALL_PIDS, 0, pidPtr, bufferSize);
                if (actualSize <= 0)
                {
                    return false;
                }

                var actualCount = Math.Min(actualSize / sizeof(int), pidCount);

                var process = 0;
                var thread = 0;
                foreach (var pid in pids.AsSpan(0, actualCount))
                {
                    if (pid == 0)
                    {
                        continue;
                    }

                    proc_bsdshortinfo bsdInfo;
                    var bsdSize = proc_pidinfo(pid, PROC_PIDT_SHORTBSDINFO, 0, &bsdInfo, sizeof(proc_bsdshortinfo));
                    if (bsdSize < sizeof(proc_bsdshortinfo))
                    {
                        continue;
                    }

                    process++;

                    proc_taskinfo taskInfo;
                    var taskSize = proc_pidinfo(pid, PROC_PIDTASKINFO, 0, &taskInfo, sizeof(proc_taskinfo));
                    if (taskSize >= sizeof(proc_taskinfo))
                    {
                        thread += taskInfo.pti_threadnum;
                    }
                }

                ProcessCount = process;
                ThreadCount = thread;

                UpdateAt = DateTime.Now;
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(pids);
        }

        return true;
    }
}
