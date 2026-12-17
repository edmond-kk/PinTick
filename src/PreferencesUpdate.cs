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

        private sealed partial class PreferencesWindow
        {
            private CancellationTokenSource updateRequest;

            private void ConfigureUpdates()
            {
                var repo = Find<TextBox>("UpdateRepo");
                BoardMenus.AttachEditor(owner.board.Resources, repo);
                Find<Button>("UpdateApp").Click += async (s, e) =>
                {
                    EndCapture();
                    string source = ReleaseClient.Repository;
                    // Only local builds made before a repository exists need this fallback.
                    if (source.Length == 0)
                    {
                        var input = Find<StackPanel>("UpdateSource");
                        if (input.Visibility != Visibility.Visible)
                        {
                            MaxHeight = SystemParameters.WorkArea.Height;
                            input.Visibility = Visibility.Visible;
                            Find<TextBlock>("UpdateLabel").Text = "确认更新";
                            repo.Focus();
                            return;
                        }
                        source = repo.Text;
                    }
                    await UpdateFrom(source);
                };
                Closed += (s, e) => { if (updateRequest != null) updateRequest.Cancel(); };
            }

            private async Task UpdateFrom(string source)
            {
                if (updateRequest != null || owner.exitRequested) return;
                var button = Find<Button>("UpdateApp");
                var label = Find<TextBlock>("UpdateLabel");
                var status = Find<TextBlock>("UpdateStatus");
                var repo = Find<TextBox>("UpdateRepo");
                var options = Find<ScrollViewer>("OptionsScroll");
                string original = label.Text;
                status.Visibility = Visibility.Collapsed;
                label.Text = "正在检查…";
                button.IsEnabled = repo.IsEnabled = options.IsEnabled = false;
                var request = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                updateRequest = request;
                try
                {
                    var assembly = typeof(Program).Assembly;
                    var progress = new Progress<int>(percent =>
                    {
                        if (updateRequest == request) label.Text = "下载中 " + percent + "%";
                    });
                    using (var client = new ReleaseClient(source, assembly.GetName().Version,
                        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
                    using (var package = await client.Download(assembly.Location, progress, request.Token))
                    {
                        request.Token.ThrowIfCancellationRequested();
                        if (!IsLoaded || owner.exitRequested) return;
                        if (package == null)
                        {
                            status.Text = "当前已是最新正式版。";
                            status.Visibility = Visibility.Visible;
                            return;
                        }
                        if (!owner.FinishInput()) throw new InvalidOperationException("请先保存当前待办。");
                        package.Install();
                        owner.PendingUpdate = package;
                        try { owner.ExitFromTray(); }
                        finally
                        {
                            if (!owner.exitRequested)
                            {
                                owner.PendingUpdate = null;
                                package.Rollback();
                            }
                        }
                    }
                }
                catch (Exception error)
                {
                    if (!IsLoaded) return;
                    if (request.IsCancellationRequested || error is OperationCanceledException)
                        status.Text = "更新超时，请稍后重试。";
                    else if (error is HttpRequestException) status.Text = "无法连接 GitHub，请检查网络后再试。";
                    else if (error is UnauthorizedAccessException) status.Text = "当前目录不可写，请将 PinTick 移到可写目录后重试。";
                    else if (error is InvalidDataException || error is ArgumentException || error is InvalidOperationException)
                        status.Text = error.Message;
                    else status.Text = "更新失败，请检查目录权限和磁盘空间后重试。";
                    status.Visibility = Visibility.Visible;
                }
                finally
                {
                    updateRequest = null;
                    request.Dispose();
                    button.IsEnabled = repo.IsEnabled = options.IsEnabled = true;
                    label.Text = original;
                }
            }
        }
    }
}
