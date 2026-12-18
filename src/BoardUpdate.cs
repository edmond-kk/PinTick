using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        internal UpdatePackage PendingUpdate { get; private set; }

        private CancellationTokenSource updateRequest;
        private readonly System.Windows.Threading.DispatcherTimer updateNotice =
            new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };

        private void ConfigureUpdates()
        {
            var repo = Find<TextBox>("UpdateRepo");
            BoardMenus.AttachEditor(board.Resources, repo);
            Find<Button>("ConfirmUpdate").Click += async (s, e) => await UpdateFrom(repo.Text);
            Find<Button>("DismissUpdate").Click += (s, e) => DismissUpdate();
            updateNotice.Tick += (s, e) => DismissUpdate();
            Closed += (s, e) => DismissUpdate();
        }

        private void DismissUpdate()
        {
            updateNotice.Stop();
            if (updateRequest != null) updateRequest.Cancel();
            Find<Border>("UpdatePanel").Visibility = Visibility.Collapsed;
        }

        private async void BeginUpdate()
        {
            if (updateRequest != null || syncingPlugins || pluginEdits != 0 || exitRequested || !FinishInput()) return;
            updateNotice.Stop();
            Find<Border>("UpdatePanel").Visibility = Visibility.Visible;
            string source = ReleaseClient.Repository;
            // Unbound local builds can still specify a trusted repository.
            if (source.Length == 0)
            {
                Find<TextBlock>("UpdateStatus").Text = "请填写可信的 GitHub 仓库，更新会下载并运行其中的 PinTick。";
                Find<DockPanel>("UpdateSource").Visibility = Visibility.Visible;
                Find<TextBox>("UpdateRepo").Focus();
                return;
            }
            await UpdateFrom(source);
        }

        private async Task UpdateFrom(string source)
        {
            if (updateRequest != null || syncingPlugins || pluginEdits != 0 || exitRequested) return;
            var status = Find<TextBlock>("UpdateStatus");
            var input = Find<DockPanel>("UpdateSource");
            input.Visibility = Visibility.Collapsed;
            status.Text = "正在检查更新…";
            var request = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            updateRequest = request;
            try
            {
                var assembly = typeof(Program).Assembly;
                var progress = new Progress<int>(percent =>
                {
                    if (updateRequest == request) status.Text = "下载中 " + percent + "%";
                });
                using (var client = new ReleaseClient(source, assembly.GetName().Version,
                    new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
                using (var package = await client.Download(assembly.Location, progress, request.Token))
                {
                    request.Token.ThrowIfCancellationRequested();
                    if (!IsLoaded || exitRequested) return;
                    if (package == null)
                    {
                        await UpdateInstalledPlugins(false);
                        return;
                    }
                    if (taskEditor != null || preferencesWindow != null || palette != null || draftPhoto != null || dragItem != null)
                        throw new InvalidOperationException("请先完成当前操作，再点击更新。");
                    if (!FinishInput()) throw new InvalidOperationException("请先保存当前待办。");
                    package.Install();
                    PendingUpdate = package;
                    try { ExitFromTray(); }
                    finally
                    {
                        if (!exitRequested)
                        {
                            PendingUpdate = null;
                            package.Rollback();
                        }
                    }
                }
            }
            catch (Exception error)
            {
                if (!IsLoaded || Find<Border>("UpdatePanel").Visibility != Visibility.Visible) return;
                if (request.IsCancellationRequested || error is OperationCanceledException)
                    status.Text = "更新超时，请稍后重试。";
                else if (error is HttpRequestException) status.Text = "无法连接 GitHub，请检查网络后再试。";
                else if (error is UnauthorizedAccessException) status.Text = "当前目录不可写，请将 PinTick 移到可写目录后重试。";
                else if (error is InvalidDataException || error is ArgumentException || error is InvalidOperationException)
                    status.Text = error.Message;
                else status.Text = "更新失败，请检查目录权限和磁盘空间后重试。";
                if (ReleaseClient.Repository.Length == 0) input.Visibility = Visibility.Visible;
            }
            finally
            {
                updateRequest = null;
                request.Dispose();
            }
        }
    }
}
