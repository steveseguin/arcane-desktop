using ArcaneDesktop;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static partial class ControlGoalTests
{
    static async Task Recovery()
    {
        var token=CancellationToken.None;
        foreach (string mode in new[]{"pick","detail","button","wizard","revision","hidden","site","model","pause","limit","cancel","changed"}) {
            var fixture=new Fixture("help"){StatusOnly=mode=="button",Wizard=mode=="wizard"};
            var session=fixture.Session;
            using (var model=new ArcaneServer("http://127.0.0.1",fixture,true){Model="fixture"}) {
                try {
                    await session.StartGuideAsync(token);
                    var goal=new ControlGoal(fixture.Wizard?"Step through the wizard":Goal,session,await session.SceneAsync(token));
                    if (mode=="detail") fixture.Answers.Enqueue("1 follow");
                    var result=await goal.RunAsync(model,()=>{},_=>{},token);
                    var ticket=result.Recovery;
                    Check(ticket!=null && goal.CanHelp && !goal.CanResume && ticket.Options.Count==(mode=="detail"?1:2) &&
                        result.Review==null && result.Evidence==null && (fixture.Wizard || ticket.TaskText==Goal),"planning stop "+mode);
                    var link=ticket.Options.SingleOrDefault(o=>o.Navigate);
                    Check((link==null)==(mode=="detail"),"already followed ID stays out of the picker even if renamed");
                    var button=ticket.Options.Single(o=>!o.Navigate);
                    Task<GoalResult> Pick(GoalOption option) =>
                        goal.RecoverAsync(ticket,option,null,()=>{},_=>{},token);
                    Task<GoalResult> Clarify(string detail) =>
                        goal.RecoverAsync(ticket,null,detail,()=>{},_=>{},token);
                    async Task Reject(Task<GoalResult> attempt) {
                        try { await attempt; throw new Exception("Accepted invalid continuation "+mode); }
                        catch (InvalidOperationException) { }
                    }
                    if (mode=="pick") {
                        var ranked=await goal.RankAsync(ticket,token);
                        Check(ranked.First()==button && ticket.Options.First()==link,"suggestion only changes order");
                        fixture.Suggestion=41;
                        Check((await goal.RankAsync(ticket,token)).SequenceEqual(ticket.Options),"hidden suggestion excluded");
                        await Reject(Pick(new GoalOption(link.Target,link.Move)));
                        await Reject(goal.RecoverAsync(ticket,link,"Unsent",()=>{},_=>{},token));
                        Check(fixture.Payloads.Count==1 && fixture.Inputs.Count==0,"no suggestion dispatch or transfer");
                        fixture.Answers.Enqueue("3 done");
                        result=await Pick(link);
                        Check(result.Evidence=="Library" && result.Calls==2 && result.Actions==1 &&
                            fixture.Payloads.Last().Contains("Directory 0") && !fixture.Payloads.Last().Contains("Unsent"),
                            "continue after exactly one fresh follow");
                        await Reject(Pick(link));
                        Check(fixture.Inputs.SequenceEqual(new[]{"follow"}),"no repeated link");
                    } else if (mode=="detail") {
                        foreach (var invalid in new[]{""," ","\nnext","my password",new string('x',512)}) await Reject(Clarify(invalid));
                        Check(fixture.Payloads.Count==2 && ticket.LastStep.Contains("Directory 0"),"retained progress");
                        fixture.Answers.Enqueue("2 activate");
                        fixture.Hidden="Clock tick outside the preview";
                        fixture.ExtraRevision++;
                        result=await Clarify("Use Preview");
                        var payload=fixture.Payloads.Last();
                        Check(result.Review?.Steps.Single().Target.Name=="Preview" && result.Actions==1 && result.Calls==3 &&
                            payload.Contains("Directory 0") && Json.Str(Json.Read(payload),"task")==Goal+" — Use Preview" &&
                            !payload.Contains("Private card notes") && !payload.Contains("Clock tick") && fixture.Inputs.SequenceEqual(new[]{"follow"}),
                            "clarification retains history, privacy and review");
                        await Reject(Clarify("again"));
                    } else if (mode=="wizard") {
                        result=await Pick(button);
                        var first=result.Review;
                        result=await goal.RunReviewedAsync(first,()=>{},_=>{},token);
                        ticket=result.Recovery;
                        Check(ticket.Options.Any(o=>o.Target.Name=="Next"),"next page can offer Next");
                        fixture.Answers.Enqueue("2 activate");
                        result=await Clarify("Use Next again");
                        Check(result.Review!=first && result.Review.Steps.Single().Target.Name=="Next" &&
                            fixture.Inputs.Count==1,"same name, fresh approval required");
                        await Reject(goal.RunReviewedAsync(first,()=>{},_=>{},token));
                        fixture.Answers.Enqueue("3 done");
                        result=await goal.RunReviewedAsync(result.Review,()=>{},_=>{},token);
                        Check(result.Evidence=="Reports 2" && fixture.Inputs.SequenceEqual(new[]{"activate","activate"}),
                            "each wizard step gets its own grant");
                    } else if (mode=="button") {
                        result=await Pick(button);
                        var plan=result.Review;
                        Check(plan?.Steps.Single().Target.Name=="Preview" && fixture.Inputs.Count==0 &&
                            goal.CanResume && !goal.CanHelp && fixture.Payloads.Count==1,"manual click must wait");
                        await Reject(Pick(button));
                        fixture.Answers.Enqueue("2 activate");
                        result=await goal.RunReviewedAsync(plan,()=>{},_=>{},token);
                        Check(result.Review==null && result.Recovery!=null && result.Recovery.Options.All(o=>o.Target.Name!="Preview"),
                            "prior click cannot reappear in the picker or a proposal");
                        await Reject(goal.RunReviewedAsync(plan,()=>{},_=>{},token));
                        Check(fixture.Inputs.SequenceEqual(new[]{"activate"}),"one grant");
                    } else if (mode=="limit") {
                        var remaining=goal.Remaining;
                        for (int i=1;i<ControlGoal.MaxCalls;i++) {
                            result=await Clarify("more");
                            await Reject(Pick(link));
                            ticket=result.Recovery;
                        }
                        Check(ticket==null && result.Calls==ControlGoal.MaxCalls && !goal.CanHelp &&
                            goal.Remaining<remaining && fixture.Inputs.Count==0,"help cannot extend time or calls");
                    } else {
                        if (mode=="model") { model.Model="different"; await Reject(Pick(link)); }
                        else if (mode=="pause") { goal.Pause(); await Reject(Pick(link)); }
                        else if (mode=="cancel") {
                            try {
                                await goal.RecoverAsync(ticket,link,null,()=>{},_=>{},new CancellationToken(true));
                                throw new Exception("Ignored cancellation");
                            } catch (OperationCanceledException) { }
                        } else {
                            if (mode=="revision") fixture.ExtraRevision++;
                            if (mode=="hidden") fixture.Hidden="Other private text";
                            if (mode=="site") fixture.Origin="https://elsewhere.test";
                            if (mode=="changed") fixture.Screen++;
                            result=mode=="site" || mode=="changed"?await Clarify("more"):await Pick(link);
                            Check(result.Recovery==null && result.Review==null && result.Evidence==null,"stale stop");
                        }
                        await Reject(Pick(link));
                        Check(!goal.CanHelp && fixture.Inputs.Count==0 && fixture.Payloads.Count==1,"no new input or data "+mode);
                    }
                } finally { await session.CloseAsync(); }
            }
        }
        Console.WriteLine("PASS stalled goals, Cylon ordering, manual picks, clarification, replay, expiry budget and drift");
    }
}
