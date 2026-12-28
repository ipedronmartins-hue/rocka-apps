using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.Background;
using Windows.Foundation.Collections;

namespace Rocka
{
    /// <summary>One app asks another to fetch again what it leaves for the home and the lock, without opening it. Nothing goes along but "done" or not.</summary>
    public static class Atualiza
    {
        public const string Service = "rocka.atualiza"; private const string Ours = "_dq4cmwdyh1fdt";
        private static readonly object Door = new object(); private static Task<Func<Task>> _now; private static DateTime _since;

        /// <summary>
        /// In the app that is asked. False when the task is not this one. The work gives null when nothing came, or what is left to do after
        /// the answer (the tile, the lock), which may be slow: who asked is not kept waiting for it. Two that ask together share one turn.
        /// </summary>
        public static bool Serve(BackgroundActivatedEventArgs args, Func<Task<Func<Task>>> work)
        {
            AppServiceTriggerDetails details = args.TaskInstance.TriggerDetails as AppServiceTriggerDetails; if (details == null || details.Name != Service) return false;
            BackgroundTaskDeferral deferral = args.TaskInstance.GetDeferral(); int done = 0; Task rest = Task.CompletedTask; Action finish = () => { if (Interlocked.Exchange(ref done, 1) == 0) try { deferral.Complete(); } catch (Exception) { } };
            args.TaskInstance.Canceled += (s, r) => finish(); bool ours = details.CallerPackageFamilyName.EndsWith(Ours, StringComparison.Ordinal);
            details.AppServiceConnection.ServiceClosed += async (s, e) => { try { await Task.WhenAny(rest, Task.Delay(20000)); } catch (Exception) { } finish(); };
            details.AppServiceConnection.RequestReceived += async (c, e) =>
            {
                AppServiceDeferral d = e.GetDeferral(); TaskCompletionSource<bool> end = new TaskCompletionSource<bool>(); rest = end.Task;
                try
                {
                    Func<Task> after = null; bool mine = false;
                    if (ours) try { Task<Func<Task>> t; lock (Door) { mine = _now == null || _now.IsCompleted || DateTime.UtcNow - _since > TimeSpan.FromSeconds(30); if (mine) { _since = DateTime.UtcNow; _now = work(); } t = _now; } after = await t; } catch (Exception ex) { Falhas.Write("atualiza", ex, "work"); }
                    try { await e.Request.SendResponseAsync(new ValueSet { ["ok"] = after != null }); } finally { d.Complete(); }
                    if (mine && after != null) await after();
                }
                catch (Exception) { }
                finally { end.TrySetResult(true); }
            };
            return true;
        }

        /// <summary>In the app that asks. False too when the other is old and does not know this.</summary>
        public static async Task<bool> PedirAsync(string family)
        {
            try
            {
                using (AppServiceConnection c = new AppServiceConnection { AppServiceName = Service, PackageFamilyName = family })
                {
                    Task<AppServiceConnectionStatus> open = c.OpenAsync().AsTask(); if (await Task.WhenAny(open, Task.Delay(8000)) != open || open.Result != AppServiceConnectionStatus.Success) return false;
                    Task<AppServiceResponse> a = c.SendMessageAsync(new ValueSet { ["do"] = "atualizar" }).AsTask(); if (await Task.WhenAny(a, Task.Delay(25000)) != a || a.Result.Status != AppServiceResponseStatus.Success) return false;
                    object ok; return a.Result.Message.TryGetValue("ok", out ok) && ok is bool && (bool)ok;
                }
            }
            catch (Exception ex) { Falhas.Write("atualiza", ex, "ask"); return false; }
        }
    }
}
