using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // A single reviewed value between two existing sessions. Neither scene is
    // rediscovered or rebound to a different control on behalf of an approval.
    internal sealed class ControlDraft
    {
        static readonly TimeSpan Maximum=TimeSpan.FromSeconds(30);
        readonly Stopwatch age=Stopwatch.StartNew();
        readonly TimeSpan validity;
        readonly ObservationSession browser,window;
        readonly ControlRequest change;
        int spent;

        internal ObservedControl Source {get;}
        internal ObservedControl Target => change.Target;
        internal string Text => change.Text;

        ControlDraft(ObservationSession browser,ObservedControl source,ObservationSession window,
            ControlRequest change,TimeSpan validity)
        {
            this.browser=browser;
            Source=source;
            this.window=window;
            this.change=change;
            this.validity=validity;
        }

        internal static ControlDraft Review(ObservationSession browser,ObservedControl source,
            ObservationSession window,ObservedControl target,TimeSpan? validFor=null)
        {
            if (browser==null || window==null || browser==window) return null;
            var change=ControlRequest.Draft(source,browser.DraftScene(true),target,window.DraftScene(false));
            if (change==null) return null;
            return new ControlDraft(browser,source,window,change,validFor.HasValue && validFor.Value<Maximum ? validFor.Value : Maximum);
        }

        bool Current() => browser.DraftScene(true)?.Contains(Source)==true && window.DraftScene(false)?.Contains(Target)==true;

        internal async Task<string> CommitAsync(CancellationToken token,Action verifyDestination=null)
        {
            if (Interlocked.Exchange(ref spent,1)!=0) return "withheld";
            bool submitted=false;
            try {
                using (var stop=CancellationTokenSource.CreateLinkedTokenSource(token,browser.Closed,window.Closed)) {
                    var remaining=validity-age.Elapsed;
                    if (remaining<=TimeSpan.Zero || !Current()) return "withheld";
                    stop.CancelAfter(remaining);
                    var ct=stop.Token;
                    if (!await window.RecheckDraftAsync(Target,ct) || !await browser.RecheckDraftAsync(Source,ct))
                        return "withheld";
                    ct.ThrowIfCancellationRequested();
                    verifyDestination?.Invoke();
                    if (!Current() || ct.IsCancellationRequested || age.Elapsed>=validity) return "withheld";
                    submitted=true;
                    var receipt=await window.ApplyAsync(change,ct);
                    return ct.IsCancellationRequested ? "unknown" : receipt;
                }
            } catch (Exception) {
                // Once submitted, a lost reply cannot establish that nothing happened.
                return submitted ? "unknown" : "withheld";
            }
        }
    }
}
