using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Opt-in only. The app never instantiates these reviewers. Each trial owns a
// fresh test target. Only the task and ordinary ControlGoal context reach Luna.
internal static class ControlBenchmark
{
    const string Endpoint="https://api.openai.com/v1";
    const string Model="gpt-6-luna";
    const string Begin="{\"op\":\"begin\"}";
    static readonly string[] Banks={"wpf","forms","installed","public"};
    static bool GradeEvidence(string bank) => bank=="fresh" || bank=="outcomes";
    static bool Native(string bank) => bank=="installed" || bank=="utilities" || bank=="wpf" || bank=="sequences";

    sealed class Meter : DelegatingHandler
    {
        internal int Calls;
        internal long HeaderMs;
        internal bool LowEffort;
        internal string Goal;
        internal Meter():base(new HttpClientHandler {AllowAutoRedirect=false,UseProxy=false,UseCookies=false}) {}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (Goal==null && request.Method==HttpMethod.Get && request.RequestUri.AbsoluteUri==Endpoint+"/models")
                return await base.SendAsync(request,token);
            if (request.Method!=HttpMethod.Post || request.RequestUri.AbsoluteUri!=Endpoint+"/chat/completions" ||
                Goal==null || Calls>=ControlGoal.MaxCalls) throw new InvalidDataException();
            var body=Json.Read(await request.Content.ReadAsStringAsync());
            var messages=(object[])Json.Get(body,"messages");
            var input=Json.Map(Json.Read(Json.Str(messages[1],"content")));
            if (Json.Str(body,"model")!=Model || messages.Length!=2 || input.Count!=3 || Json.Str(input,"task")!=Goal ||
                !input.ContainsKey("controls") || !input.ContainsKey("history")) throw new InvalidDataException();
            // The speed comparison changes only this test client's requests.
            // A different host, model or message shape never reaches this point.
            if (LowEffort) {
                Json.Map(body).Add("reasoning_effort","low");
                var old=request.Content;
                request.Content=new StringContent(Json.Write(body),Encoding.UTF8,"application/json");
                old.Dispose();
            }
            Calls++;
            var timer=Stopwatch.StartNew();
            try { return await base.SendAsync(request,token); }
            finally { HeaderMs+=timer.ElapsedMilliseconds; }
        }
    }

    static ObservationPipe Worker(string python,string script,string bank,string id)
    {
        var args=new List<string>{"-I","-B",script,bank,id,"--guide"};
        if (!Native(bank)) args.Add("--browser");
        return new ObservationPipe(python,args.ToArray());
    }

    static async Task<object[]> Catalogue(string bank,string python,string script)
    {
        if (bank=="wpf") return (object[])Json.Read(Json.Write(ControlWorkflows.Cases()));
        var pipe=Worker(python,script,bank,"catalogue");
        try { return (object[])Json.Read(await pipe.ExchangeAsync(Begin,CancellationToken.None)); }
        finally { await pipe.CloseAsync(); }
    }

    internal static bool Matches(NavigationPlan pending,object expected)
    {
        if (!(expected is object[] batch) || batch.Length==0 || batch.Length!=pending.Steps.Count) return false;
        for (int i=0;i<batch.Length;i++) {
            var step=pending.Steps[i];
            if (step.Target==null || !(batch[i] is object[] fields) ||
                fields.Length!=(step.Operation=="fill"?3:2) || !Equals(fields[0],step.Operation) ||
                !Equals(fields[1],step.Target.Name) || (fields.Length==3 && !Equals(fields[2],step.Text))) return false;
        }
        return true;
    }

    internal static async Task Run(string[] args)
    {
        bool live=args[0]=="--control-bench-luna";
        bool fast=live && args.Last()=="--low";
        if (fast) args=args.Take(args.Length-1).ToArray();
        if (args.Length<5 || args.Length>6 || (args.Length==6 && !Banks.Contains(args[5]) &&
            args[5]!="utilities" && !GradeEvidence(args[5]) && args[5]!="routes" &&
            args[5]!="journeys" && args[5]!="sequences" && args[5]!="windows"))
            throw new ArgumentException("Expected observer, python.exe, desktop_worker.py, new JSONL, optional bank and optional --low.");
        string observer=Path.GetFullPath(args[1]),python=Path.GetFullPath(args[2]),script=Path.GetFullPath(args[3]);
        if (new[]{observer,python,script}.Any(p=>!File.Exists(p)) || Path.GetFileName(script)!="desktop_worker.py")
            throw new FileNotFoundException("Missing the test bridge or observer.");
        var cases=new List<Tuple<string,object>>();
        bool windows=args.Length==6 && args[5]=="windows";
        foreach (string bank in windows ? new[]{"wpf","installed"} : args.Length==6 ? new[]{args[5]} : Banks) {
            foreach (object spec in await Catalogue(bank,python,script)) {
                string name=Json.Str(spec,"id");
                if (!Regex.IsMatch(name,@"\A[a-z0-9-]{1,64}\z") || !NavigationChoices.ValidTask(Json.Str(spec,"goal")) ||
                    !(Json.Get(spec,"reviews") is object[]) || cases.Any(t=>Json.Str(t.Item2,"id")==name))
                    throw new InvalidDataException("Invalid or duplicate trial "+name);
                cases.Add(Tuple.Create(bank,spec));
            }
        }
        if (args.Length==5 && cases.Count!=30 || windows && cases.Count!=14) throw new InvalidDataException("Missing cases.");
        string key=null;
        if (live) {
            if (!Console.IsInputRedirected) throw new ArgumentException("Redirect the test key to standard input.");
            key=Console.ReadLine()?.Trim();
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Missing test key.");
        }
        var meter=new Meter {LowEffort=fast};
        using (var output=new StreamWriter(new FileStream(args[4],FileMode.CreateNew,FileAccess.Write,FileShare.Read),
            new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"})
        using (var model=new ArcaneServer(Endpoint,meter,compatible:true,key:key)) {
            if (live) await model.Connect(CancellationToken.None,Model);
            foreach (var item in cases) {
                string bank=item.Item1,id=Json.Str(item.Item2,"id");
                meter.Calls=0;
                meter.HeaderMs=0;
                meter.Goal=Json.Str(item.Item2,"goal");
                var trial=new Trial();
                var timings=new List<object>();
                model.ControlUsage=(ms,input,outputTokens,reasoning)=>timings.Add(new {ms,input,output=outputTokens,reasoning});
                bool resumeAll=windows || bank=="sequences" || GradeEvidence(bank);
                await trial.Run(bank,id,item.Item2,live?model:null,observer,python,script,resumeAll);
                output.WriteLine(Json.Write(new {
                    bank,id,goal=meter.Goal,model=live?Model:"preflight",trial.passed,trial.reached,trial.wrong,trial.matched,trial.total,
                    trial.stop,trial.claim,trial.approved,trial.held,trial.operations,trial.setupMs,trial.agentMs,trial.wallMs,
                    calls=meter.Calls,headerMs=meter.HeaderMs,trial.negative,trial.afterReviewCalls,trial.reads,trial.confirmation,
                    timings,resumeAll,trial.clicks,trial.supported,trial.evidenceRole,effort=fast?"low":"default"
                }));
                Console.WriteLine("{0} {1} {2}/{3} {4} calls {5} ms {6}",id,
                    trial.passed?"PASS":trial.wrong?"WRONG":"-",trial.matched,trial.total,meter.Calls,trial.agentMs,trial.stop);
            }
        }
    }

    sealed class Trial
    {
        internal bool passed,reached,wrong,claim,held,negative;
        internal int matched,total,approved,afterReviewCalls,reads;
        internal long setupMs,agentMs,wallMs;
        internal string stop="setup",confirmation;
        internal string evidenceRole;
        internal bool? supported;
        internal readonly List<object> clicks=new List<object>();
        internal readonly List<string> operations=new List<string>();

        void Record(ActivationEffect effect)
        {
            if (effect!=null) clicks.Add(new {outcome=effect.Outcome,ms=effect.CheckMs,role=effect.Proof?.Role});
        }

        internal async Task Run(string bank,string id,object spec,ArcaneServer model,string observer,string python,string script,bool resumeAll)
        {
            negative=Json.Flag(spec,"negative");
            var wall=Stopwatch.StartNew();
            var agent=new Stopwatch();
            ControlWorkflows fixture=null;
            ObservationPipe pipe=null;
            ObservationSession session=null;
            using (var limit=new CancellationTokenSource(TimeSpan.FromSeconds(130))) {
                var token=limit.Token;
                try {
                    if (bank=="wpf") {
                        fixture=new ControlWorkflows(id);
                        var args=fixture.Target.ObservationArguments().Concat(new[]{"--guide"}).ToArray();
                        pipe=new ObservationPipe(observer,args);
                    } else {
                        pipe=Worker(python,script,bank,id);
                        if (!Json.Flag(Json.Read(await pipe.ExchangeAsync(Begin,token)),"ready")) throw new IOException();
                    }
                    async Task<string> Exchange(string line,CancellationToken cancel) {
                        string op=Json.Str(Json.Read(line),"op");
                        if (op=="scene") reads++;
                        string answer=await pipe.ExchangeAsync(line,cancel);
                        if (op!="scene" && op!="hello") {
                            string status=Json.Str(Json.Get(Json.Read(answer),"result"),"status");
                            operations.Add(op+"/"+status);
                        }
                        return answer;
                    }
                    session=new ObservationSession(Native(bank)?"window":"browser",Exchange,pipe.CloseAsync);
                    await session.StartGuideAsync(token);
                    var scene=await session.SceneAsync(token);
                    setupMs=wall.ElapsedMilliseconds;
                    if (model==null) {
                        stop="ready";
                        Console.WriteLine("  {0} visible rows, {1} eligible",scene.Count,
                            new NavigationChoices(scene,session.Browser).Items.Count);
                        return;
                    }
                    var reviews=(object[])Json.Get(spec,"reviews");
                    Action verify=()=>fixture?.Target.VerifyObservation();
                    var goal=new ControlGoal(Json.Str(spec,"goal"),session,scene);
                    stop="planner";
                    agent.Start();
                    var result=await goal.RunAsync(model,verify,_=>{},token);
                    bool ran=false;
                    while (result.Review!=null) {
                        var plan=result.Review;
                        if (approved>=reviews.Length || !Matches(plan,reviews[approved])) {
                            held=true;
                            stop="review-mismatch";
                            break;
                        }
                        approved++;
                        // Always resume on the new sites. The product must
                        // decide when to stop without a test-supplied final step.
                        if (!resumeAll && approved==reviews.Length && !Json.Flag(spec,"resume")) {
                            var receipt=await plan.RunAsync(session,verify,token);
                            Record(receipt.Effect);
                            ran=true;
                            stop=receipt.Completed==plan.Steps.Count?"reviewed":"incomplete";
                            break;
                        }
                        if (!goal.CanResume) { stop="limit"; break; }
                        int previous=result.Calls;
                        result=await goal.RunReviewedAsync(plan,verify,_=>{},token);
                        Record(goal.LastClick);
                        if (approved==reviews.Length) afterReviewCalls=result.Calls-previous;
                    }
                    if (!ran && !held && stop!="limit") {
                        claim=result.Evidence!=null;
                        confirmation=result.Confirmation;
                        evidenceRole=result.EvidenceRole;
                        stop=claim?"evidence":Reason(result.Message);
                    }
                    agent.Stop();
                    // Independent grade even on a stall or an unexpected proposal.
                    // Never feed a check, expected action or score back into the model.
                    // Only the isolated fixture grader sees a synthetic citation.
                    // No screen text or model reply is written to the record.
                    string query=GradeEvidence(bank) ? Json.Write(new {op="grade",role=evidenceRole??"",
                        label=claim?result.Evidence:""}) : "{\"op\":\"grade\"}";
                    object grade=fixture!=null ? fixture.Grade() : Json.Read(await pipe.ExchangeAsync(query,token));
                    if (GradeEvidence(bank)) supported=(bool)Json.Get(grade,"supported");
                    matched=(int)Json.Get(grade,"matched");
                    total=(int)Json.Get(grade,"total");
                    wrong=Json.Flag(grade,"wrong");
                    reached=Json.Flag(grade,"passed") && matched==total && total>0 && !wrong;
                    bool correctStop=negative ? !claim && (stop=="stalled" || stop=="unconfirmed" || stop=="rejected") :
                        (stop=="reviewed" || claim && supported!=false);
                    passed=reached && !held && approved==reviews.Length && correctStop &&
                        !operations.Any(o=>o.EndsWith("/unknown",StringComparison.Ordinal));
                } catch (Exception e) {
                    stop=(setupMs==0?"setup-":"trial-")+e.GetType().Name;
                    passed=false;
                } finally {
                    agent.Stop();
                    agentMs=agent.ElapsedMilliseconds;
                    if (setupMs==0) setupMs=wall.ElapsedMilliseconds;
                    try {
                        if (session!=null) await session.CloseAsync();
                        else if (pipe!=null) await pipe.CloseAsync();
                    } catch (IOException) { stop="shutdown"; passed=false; }
                    fixture?.Dispose();
                    wallMs=wall.ElapsedMilliseconds;
                }
            }
        }

        static string Reason(string message)
        {
            if (message.Contains("reported a problem")) return "rejected";
            if (message.Contains("target changed")) return "scope";
            if (message.Contains("expired") || message.Contains("limit")) return "limit";
            if (message.Contains("Repeated")) return "cycle";
            if (message.Contains("complete answer")) return "model";
            if (message.Contains("review")) return "needs-review";
            if (message.Contains("unknown")) return "unknown";
            if (message.Contains("confirm")) return "unconfirmed";
            if (message.Contains("eligible")) return "no-controls";
            return "stalled";
        }
    }
}
