using System;
using System.Threading;
using System.Threading.Tasks;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private interface IPackageJob
        {
            bool IsCompleted { get; }
            string Finish();
            Task Abandon();
        }

        // The worker owns preparation. Only the caller of Finish may publish the result.
        // 后台负责准备；只有调用 Finish 的主线程可以发布结果。
        private sealed class PackageJob<T> : IPackageJob where T : IDisposable
        {
            private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
            private readonly Task<T> work;
            private readonly Func<T, string> publish;

            public PackageJob(Func<CancellationToken, T> prepare, Func<T, string> publish)
            {
                this.publish = publish;
                CancellationToken token = cancellation.Token;
                work = Task.Run(() => prepare(token), token);
            }

            public bool IsCompleted => work.IsCompleted;

            public string Finish()
            {
                try
                {
                    using (T result = work.GetAwaiter().GetResult()) return publish(result);
                }
                finally { cancellation.Dispose(); }
            }

            public Task Abandon()
            {
                cancellation.Cancel();
                // Even if preparation finished just before Cancel, its result must be disposed.
                // 不论取消前后哪边先完成，都要处置已准备好的暂存结果。
                return work.ContinueWith(task =>
                {
                    try
                    {
                        if (task.Status == TaskStatus.RanToCompletion) task.Result.Dispose();
                        else if (task.IsFaulted) _ = task.Exception;
                    }
                    finally { cancellation.Dispose(); }
                }, TaskScheduler.Default);
            }
        }

        private IPackageJob packageJob;
        private string packageFailureKey;
        private Task packageCleanup;
        private bool IsPackageBusy => packageJob != null || (packageCleanup != null && !packageCleanup.IsCompleted);

        private void StartPackageJob<T>(Func<CancellationToken, T> prepare, Func<T, string> publish, string failureKey)
            where T : IDisposable
        {
            if (IsPackageBusy) return;
            packageFailureKey = failureKey;
            packageJob = new PackageJob<T>(prepare, publish);
        }

        private void PumpPackageJob()
        {
            if (packageCleanup?.IsCompleted == true) packageCleanup = null;
            IPackageJob job = packageJob;
            if (job == null || !job.IsCompleted) return;
            packageJob = null;
            try { packageMessage = job.Finish(); }
            catch (Exception e)
            {
                Loader.Error($"KeyViewer: package operation failed: {e.Message}");
                packageMessage = string.Format(I18n.Tr(packageFailureKey), e.Message);
            }
            packageCache = null;
        }

        private void CancelPackageJob()
        {
            if (pendingPackageMigration != null) DismissProfileMigrationChoice();
            IPackageJob job = packageJob;
            if (job == null) return;
            packageJob = null;
            packageCleanup = job.Abandon();
        }
    }
}
