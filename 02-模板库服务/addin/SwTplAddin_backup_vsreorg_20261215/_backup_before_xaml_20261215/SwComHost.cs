using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace SwTplAddin
{
    /// <summary>
    /// 专用 STA COM 线程：所有 SolidWorks API 调用都在此线程串行执行，
    /// 与 Python 版 ComExecutor 的职责一致，但省去了跨进程 REST/JSON 往返。
    /// </summary>
    public sealed class SwComHost : IDisposable
    {
        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, int dwCoInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        private const int COINIT_APARTMENTTHREADED = 0x2;

        private sealed class WorkItem
        {
            public Action Run;
            public ManualResetEventSlim Done = new ManualResetEventSlim(false);
            public Exception Error;
        }

        private static readonly Lazy<SwComHost> Singleton =
            new Lazy<SwComHost>(() => new SwComHost(), true);

        private readonly BlockingCollection<WorkItem> _queue = new BlockingCollection<WorkItem>();
        private readonly Thread _thread;
        private volatile bool _disposed;

        private SwComHost()
        {
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "SwTplAddin-COM";
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        public static SwComHost Instance { get { return Singleton.Value; } }

        private void Loop()
        {
            CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED);
            try
            {
                foreach (WorkItem item in _queue.GetConsumingEnumerable())
                {
                    try { item.Run(); }
                    catch (Exception exc) { item.Error = exc; }
                    finally { item.Done.Set(); }
                }
            }
            finally
            {
                CoUninitialize();
            }
        }

        public T Run<T>(Func<T> action)
        {
            if (_disposed)
                throw new ObjectDisposedException("SwComHost");
            T result = default(T);
            Exception error = null;
            var item = new WorkItem();
            item.Run = delegate
            {
                try { result = action(); }
                catch (Exception exc) { error = exc; }
            };
            _queue.Add(item);
            if (!item.Done.Wait(TimeSpan.FromMinutes(10)))
                throw new TimeoutException("SolidWorks COM 调用超过 10 分钟未返回（可能有模态对话框）。");
            if (error != null)
                throw error;
            return result;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _queue.CompleteAdding();
            _queue.Dispose();
        }
    }
}
