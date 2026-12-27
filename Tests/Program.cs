using System;
using VanillaCore;

int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("PASS " + description);
    count++;
}

var scores = new Evidence();
Check(scores.Record(0,600,5)==1, "First event");
Check(scores.Record(4.99f,600,5)==0, "Cooldown");
Check(scores.Record(5,600,5)==2, "Cooldown boundary");
Check(scores.Record(600,600,5)==2, "Rolling window");
Check(scores.Record(1200,600,5)==1, "Old events expire");
foreach (int limit in new[]{8,12,5})
{
    var tracker = new Evidence();
    for (int i=0;i<limit-1;i++)
        if (tracker.Record(6*i,600,5) >= limit) throw new Exception("Premature threshold");
    Check(tracker.Record((limit-1)*6,600,5) == limit,"Threshold " + limit);
}
var burst = new Burst();
for (int i=0;i<13;i++) if (burst.Shot(i*.1f,true,14)) throw new Exception("Short burst");
Check(burst.Shot(1.3f,true,14),"Sustained identical aim");
Check(!burst.Shot(1.4f,true,14),"Burst not counted twice");
for (int i=0;i<100;i++)
    if (burst.Shot(i*.1f,i%6!=0,14)) throw new Exception("Changing aim");
Check(!burst.Shot(20,true,14),"Burst resets after pause");
var air = new Flight();
for (int i=0;i<12;i++)
    if (air.Sample(i*.5f,30,6)) throw new Exception("Jump");
Check(air.Sample(6,30,6),"Sustained hover");
for(int i=1;i<=16;i++)
    if (air.Sample(6+i*.5f,30-2*i,6)) throw new Exception("Falling");
Check(!air.Sample(17,30,6),"Gap resets flight");
air.Reset();
Check(!air.Sample(17.5f,30,6),"Landing resets flight");
Check(!Aim.Suspicious(19,80,12,2),"Short range ignored");
Check(!Aim.Suspicious(30,14,12,2),"Allowed spread");
Check(Aim.Suspicious(30,15,12,2),"Angular outlier");
Check(BanArguments.TryParse("76561198000000000 0", out var a) && a.Target == "76561198000000000"
    && a.Minutes == 0, "Console SteamID64 and zero");
Check(BanArguments.TryParse("  \"Example Player\"  60   Team killing  ",out var b) &&
    b.Target == "Example Player" && b.Minutes == 60 && b.Reason == "Team killing", "Quoted name and reason");
Check(BanArguments.TryParse("Player", out var c) && c.Minutes == 0, "Default duration");
Check(!BanArguments.TryParse("Player -1", out _), "Negative duration");
Check(!BanArguments.TryParse("Player 525601", out _), "Maximum duration");
Check(!BanArguments.TryParse("Player unknown", out _), "Invalid duration");
Check(!BanArguments.TryParse("\"Player", out _), "Unclosed quote");
Check(!BanArguments.TryParse("\"Player\"0", out _), "Missing separator");
Check(!BanArguments.TryParse("", out _), "No target");
Console.WriteLine($"{count} checks passed.");
