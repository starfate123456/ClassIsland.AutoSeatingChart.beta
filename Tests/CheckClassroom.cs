using AutoSeatingChart.Seating;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

static class CheckClassroom
{
    static void Assert(bool test,string message)
    {
        if (!test) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }
    static void Main(string[] args)
    {
        string dir=args[0];
        Directory.CreateDirectory(dir);
        var store=new ClassroomStore(dir);
        var initial=store.Current;
        Assert(initial.InitialSeats().Count==0 && initial.Capacity==48, "blank start");
        var roster=initial.ParseRoster("林夏，001\r\n林夏\t002\n\n向阳\n何雨\n何雨");
        var classroom=initial with { Students=roster };
        Assert(classroom.Validate()==null && roster.Select(s=>s.Id).Distinct().Count()==5,"duplicate names have distinct IDs");
        Assert(classroom.ParseRoster(classroom.ExportRoster()).SequenceEqual(roster),"round trip preserves IDs");
        Assert(classroom.ParseRoster("新名,002\n林夏,001")[0].Id==roster[1].Id,"student number preserves ID on rename");
        try{initial.ParseRoster("甲,01\n乙,01");throw new Exception("duplicate student number accepted");}
        catch(FormatException){Console.WriteLine("PASS repeated number rejected");}
        var names="林夏 陈星宇 刘畅 何川 夏禾 董璇 钱明 陈然 苏澄 周云 赵可 谢安 蒋宁 罗晴 顾珂 吴铭 李彤 王博 许诺 梁辰 叶瑶 程哲 江帆 孙悦 唐沐 胡越 沈星 杨涵 冯潇 黄楚 钟林 蔡语 朱晨 杜洋 邵欣 潘岳 田嘉 陆遥 韩旭 张澜 袁艾 胡琪 罗朗 杨雨 欧阳明月 赵昕 邓杰 孙鹏 吴凯 刘宁".Split(' ');
        Classroom Build(int n,int rows=6)=>initial with { Students=initial.ParseRoster(string.Join("\n",names.Take(n))),Rows=rows };
        for(int n=40;n<=50;n++){
            var c=Build(n,n>48?7:6);
            var seats=c.InitialSeats();
            int last=(n-1)/8, k=n-8*last;
            var columns=seats.Keys.Where(s=>s.Row==last).Select(s=>s.Col);
            Assert(c.Validate()==null && seats.Count==n && seats.Values.Distinct().Count()==n &&
               columns.SequenceEqual(Enumerable.Range((8-k)/2,k)), $"count, uniqueness and centering n={n}");
        }
        var c45=Build(45);
        var blocked=c45 with { UnavailableSeats=[new SeatId(0,1),new SeatId(5,4)] };
        Assert(blocked.InitialSeats().Count==45 && !blocked.InitialSeats().Keys.Any(blocked.UnavailableSeats.Contains),"unavailable positions");
        Assert(store.Save(blocked)==null && store.Save(Build(49))!=null && store.Current.Students.SequenceEqual(blocked.Students),"reject overcapacity before saving");
        var backup=new ClassroomStore(dir);
        Assert(backup.Current.Students.SequenceEqual(blocked.Students)&&backup.Current.UnavailableSeats.SetEquals(blocked.UnavailableSeats),"restart persisted IDs and layout");
        var plan=backup.Current.CurrentPlan!;
        Assert(plan.Id==store.Current.CurrentPlan!.Id && backup.Current.DisplaySeats().SequenceEqual(blocked.InitialSeats()),"saved plan restored on restart");
        var broken=plan with { Assignments=[..plan.Assignments] };
        broken.Assignments[1]=broken.Assignments[0];
        Assert(store.Save(blocked with { CurrentPlan=broken })!=null,"reject plan with duplicate assignments");
        Assert(store.Save(blocked with {PanelPercent=90})==null && store.Current.CurrentPlan!.Id==plan.Id,"size-only change preserves plan ID");
        Assert(new ClassroomStore(dir).Current.PanelPercent==90,"persist panel size");
        Assert(store.Save(c45)==null, "second write creates backup");
        var file=Path.Combine(dir,"classroom.json");
        File.WriteAllText(file,"{broken");
        var recover=new ClassroomStore(dir);
        Assert(recover.Notice!=null && recover.Current.Students.SequenceEqual(blocked.Students),"corrupt primary fallback");
        Assert(recover.Save(c45)==null && File.ReadAllText(file+".damaged")=="{broken" && new ClassroomStore(dir).Current.Students.Count==45,"recover without overwriting good backup");
        File.WriteAllText(file,"{\"SchemaVersion\":99}");
        Assert(new ClassroomStore(dir).Save(c45)!=null && File.ReadAllText(file).Contains("99"),"future version protected");
        var rng=new Random(301);
        for(int n=40;n<=50;n++){
            var input=Build(n,n>48?7:6);
            var preview=new SeatEditor(input);
            for(int j=0;j<100;j++){
                var old=preview.Draft.DisplaySeats();
                preview.Shuffle(rng);
                var map=preview.Draft.DisplaySeats();
                if(map.Count!=n || map.Values.Distinct().Count()!=n || !map.Keys.SequenceEqual(input.InitialSeats().Keys)
                    || preview.Draft.Validate()!=null || map.SequenceEqual(old))throw new Exception("shuffle "+n);
            }
        }
        Assert(true,"1100 seeded shuffles n=40..50 unique centered complete");
        var second=Path.Combine(dir,"new");
        var target=new ClassroomStore(second);
        Assert(target.Save(blocked)==null,"set up blocked classroom");
        var editor=new SeatEditor(target.Current);
        editor.Shuffle(rng);
        Assert(!editor.Draft.DisplaySeats().Keys.Any(blocked.UnavailableSeats.Contains) && target.Current.CurrentPlan!.Kind=="snapshot","shuffle preview isolated, excludes blocked");
        Assert(target.Save(editor.Draft)==null && target.Current.Rounds.Count==1,"one applied shuffle creates one round");
        Assert(target.Save(target.Current)==null && target.Current.Rounds.Count==1,"resave does not duplicate rounds");
        var original=target.Current.DisplaySeats();
        var a=original.Keys.First();var b=original.Keys.Skip(1).First();
        var empty=Enumerable.Range(0,48).Select(k=>new SeatId(k/8,k%8)).First(k=>!blocked.UnavailableSeats.Contains(k) && !original.ContainsKey(k));
        editor=new SeatEditor(target.Current);
        editor.Tap(empty);editor.Tap(blocked.UnavailableSeats.First());
        Assert(!editor.CanUndo && editor.Selected==null,"ignore empty source and blocked cell");
        editor.Tap(a);editor.Tap(a);
        Assert(editor.Selected==null && !editor.CanUndo,"tap again to cancel");
        editor.Tap(a);editor.CancelSelection();
        Assert(editor.Selected==null,"cancel selection explicitly");
        editor.Tap(a);editor.Tap(b);
        Assert(editor.Draft.DisplaySeats()[a]==original[b] && editor.Draft.DisplaySeats()[b]==original[a],"manual swap");
        editor.Tap(b);editor.Tap(empty);
        Assert(editor.Draft.DisplaySeats()[empty]==original[a]&&!editor.Draft.DisplaySeats().ContainsKey(b),"move to empty");
        editor.Undo();
        Assert(!editor.Draft.DisplaySeats().ContainsKey(empty) && editor.Draft.DisplaySeats()[b]==original[a],"undo move");
        Assert(target.Save(editor.Draft)==null && target.Current.Rounds.Count==1 && target.Current.CurrentPlan!.Kind=="manual" &&
            target.Current.RecentSeats[original[a].Id].Last()==b && target.Current.RecentSeats[original[b].Id].Last()==a,"manual change records actual seats but no round");
        var planId=target.Current.CurrentPlan!.Id;
        Assert(target.Save(blocked with {PanelPercent=88})==null && new ClassroomStore(second).Current.CurrentPlan!.Id==planId,"resize and restart preserve manual plan");
        for(int i=0;i<8;i++){editor=new SeatEditor(target.Current);editor.Shuffle(rng);if(target.Save(editor.Draft)!=null)throw new Exception("save");}
        Assert(target.Current.Rounds.Count==5 && target.Current.RecentSeats.Values.All(h=>h.Count<=5),"history capped at 5");
        var legacy=Path.Combine(dir,"m2");Directory.CreateDirectory(legacy);
        File.Copy(args[2],Path.Combine(legacy,"classroom.json"));
        var migrated=new ClassroomStore(legacy);
        Assert(migrated.Current.Students.Count==45 && migrated.Current.SchemaVersion==5 && migrated.Current.RecentSeats.Count==45 &&
            migrated.Save(migrated.Current)==null && File.ReadAllText(Path.Combine(legacy,"classroom.json.bak"))==File.ReadAllText(args[2]),"M2 migration keeps original backup");
        var m3=Path.Combine(dir,"m3"); Directory.CreateDirectory(m3);
        File.Copy(args[3],Path.Combine(m3,"classroom.json"));
        var upgraded=new ClassroomStore(m3);
        var prior=System.Text.Json.JsonSerializer.Deserialize<Classroom>(File.ReadAllText(args[3]))!;
        Assert(upgraded.Current.SchemaVersion==5 && upgraded.Current.CurrentPlan!.Id==prior.CurrentPlan!.Id &&
            upgraded.Current.Students.SequenceEqual(prior.Students) && upgraded.Current.RecentSeats.Count==prior.RecentSeats.Count &&
            upgraded.Save(upgraded.Current)==null && File.ReadAllText(Path.Combine(m3,"classroom.json.bak"))==File.ReadAllText(args[3]),"M3 upgrade keeps plan, IDs, history and backup");
        var settings=new Grouping(c45);
        Assert(settings.Groups.Count==4 && settings.Students.All(s=>s.GroupId==null) && settings.Capacity(0)==12,"suggest four zones, no invented membership");
        settings.AssignEvenly();
        Assert(Enumerable.Range(0,4).Select(settings.MemberCount).SequenceEqual(new[]{12,11,11,11}),"balanced roster assignment");
        var ed4=new SeatEditor(c45);
        ed4.ChangeGroups(settings.Build(),true,rng);
        Assert(GroupBalancer.Outside(ed4.Draft).Count==0 && ed4.Draft.Validate()==null,"no overflow when all fit");
        settings.Rename(0,"晨光组");
        settings.Assign(12,0);settings.Assign(13,0);
        var shifted=settings.Build();
        ed4.ChangeGroups(shifted,true,rng);
        var overflow=GroupBalancer.Outside(ed4.Draft);
        Assert(overflow.Count==2 && overflow.All(x=>x.Group.Name=="晨光组" && x.Seat.Col==2 && x.Student.GroupId==settings.Groups[0].Id),"overflow uses nearest free column and preserves membership");
        Assert(ed4.Draft.DisplaySeats().Values.Select(x=>x.Id).Distinct().Count()==45,"all students seated once");
        var cross=ed4.Draft;
        ed4.Undo();
        Assert(GroupBalancer.Outside(ed4.Draft).Count==0 && ed4.Draft.Groups[0].Name!="晨光组","undo restores group configuration too");
        ed4.ChangeGroups(shifted,false);
        Assert(ed4.Draft.Groups[0].Name=="晨光组" && ed4.Draft.CurrentPlan!.Id!=cross.CurrentPlan!.Id,"configure groups without regenerating");
        var gstore=new ClassroomStore(Path.Combine(dir,"groups"));
        Assert(gstore.Save(cross)==null && gstore.Current.Rounds.Count==1,"saved balanced plan counts once");
        var again=new ClassroomStore(Path.Combine(dir,"groups"));
        Assert(again.Current.CurrentPlan!.Strategy=="groupBalanced" && again.Current.Groups.SequenceEqual(cross.Groups) &&
            again.Current.Zones.SequenceEqual(cross.Zones) && again.Current.ParseRoster(again.Current.ExportRoster()).SequenceEqual(cross.Students)
            && GroupBalancer.Outside(again.Current).SequenceEqual(overflow),"restart preserves groups, zones, membership, assignment and warning");
        var fixedEditor=new SeatEditor(again.Current);
        fixedEditor.Tap(new SeatId(0,0));fixedEditor.Tap(new SeatId(0,4));
        Assert(GroupBalancer.Outside(fixedEditor.Draft).Count==4 && fixedEditor.Draft.CurrentPlan!.Strategy=="groupBalanced" &&
            again.Save(fixedEditor.Draft)==null && again.Current.Rounds.Count==1,"manual cross-zone swap updates details without adding round");
        var bad=shifted with { Zones=[..shifted.Zones] };
        bad.Zones[0]=bad.Zones[0] with { ColEnd=2 };
        Assert(bad.Validate()!=null,"reject overlapping zones");
        settings.Rename(0,settings.Groups[1].Name);
        Assert(settings.Build().Validate()!=null,"reject duplicate group names");
        settings.Rename(0,"晨光组");
        Assert(settings.Resize(0,1) && settings.Capacity(0)==18 && settings.Capacity(1)==6 && settings.Build().Validate()==null,"adjust contiguous boundaries");
        var removeId=settings.Groups[0].Id;settings.Remove(0);
        Assert(settings.Build().Validate()==null && settings.Students.All(x=>x.GroupId!=removeId) && settings.Students.Count(x=>x.GroupId==null)==14,"deleted group keeps students");
        settings.Add();
        Assert(settings.Groups.Count==4 && settings.Build().Validate()==null,"add and repartition");
        Assert(settings.Groups.Select(g=>g.Number).Distinct().Count()==4 && settings.Groups.Last().Number==1 && settings.Groups[0].Number==2,"badge numbers survive deletion and adding a new group");
        var part=new Grouping(classroom);
        part.AssignEvenly();part.Assign(0,null);part.Assign(3,null);
        var mixed=new SeatEditor(classroom);
        mixed.ChangeGroups(part.Build(),true,rng);
        Assert(mixed.Draft.DisplaySeats().Values.Select(p=>p.Id).Distinct().Count()==5 && GroupBalancer.Outside(mixed.Draft).Count==0,"duplicate names and ungrouped students");
        var noSeats=new Grouping(Build(36) with {UnavailableSeats=Enumerable.Range(0,6).SelectMany(r=>new[]{new SeatId(r,0),new SeatId(r,1)}).ToHashSet()});
        noSeats.AssignEvenly();
        var blockedGroup=new SeatEditor(noSeats.Build());blockedGroup.ChangeGroups(noSeats.Build(),true,rng);
        Assert(GroupBalancer.Outside(blockedGroup.Draft).Count==9 && blockedGroup.Draft.DisplaySeats().Keys.All(k=>k.Col>1),"entire unavailable zone rerouted to valid seats");
        try {GroupBalancer.Generate(shifted with {Rows=5},rng);throw new Exception("overcapacity");}
        catch(ArgumentException){Assert(true,"overcapacity rejected before assigning");}
        for(int j=0;j<1600;j++)
        {
            int n=rng.Next(40,51);
            var room=Build(n,n>48?7:6);
            var disabled=Enumerable.Range(0,room.Capacity).OrderBy(_=>rng.Next()).Take(rng.Next(0,room.Capacity-n+1)).Select(v=>new SeatId(v/8,v%8)).ToHashSet();
            room=room with {UnavailableSeats=disabled};
            var groups=new Grouping(room);
            int count=rng.Next(1,9);
            while(groups.Groups.Count>count) groups.Remove(0);
            while(groups.Groups.Count<count) groups.Add();
            for(int t=0;t<4;t++) groups.Resize(rng.Next(count),rng.Next(2)==1 ? 1 : -1);
            for(int p=0;p<n;p++) groups.Assign(p,p>0 && rng.Next(5)==0?null:rng.Next(count));
            var preview=new SeatEditor(room);
            preview.ChangeGroups(groups.Build(),true,rng);
            int need=Enumerable.Range(0,count).Sum(i=>Math.Max(0,groups.MemberCount(i)-groups.Capacity(i)));
            var plan4=preview.Draft;
            if(plan4.Validate()!=null || plan4.DisplaySeats().Count!=n || GroupBalancer.Outside(plan4).Count!=need ||
                plan4.DisplaySeats().Keys.Any(disabled.Contains) || !plan4.Students.SequenceEqual(groups.Students))
                throw new Exception("invalid group assignment trial "+j);
        }
        Assert(true,"1600 randomized group cases: minimal outside count, correct IDs, valid seats");
        var m4=Path.Combine(dir,"m4");Directory.CreateDirectory(m4);
        File.Copy(args[4],Path.Combine(m4,"classroom.json"));
        var migrated4=new ClassroomStore(m4);
        Assert(migrated4.Current.SchemaVersion==5 && migrated4.Current.Students.Count==45 && migrated4.Current.Rotation==null &&
            migrated4.Save(migrated4.Current)==null && File.ReadAllText(Path.Combine(m4,"classroom.json.bak"))==File.ReadAllText(args[4]),"M4 migration preserves backup");
        var startDate=new DateOnly(2026,12,14);
        var csv=new List<string>{"students,periods,min_mates,max_mates,max_alone,min_rows,max_rows,min_cols,max_cols,min_places,max_same_row,max_left_right_gap,max_front_back_gap,generation_ms"};
        for(int count=40;count<=50;count++){
            var room=Build(count,count>48?7:6);
            var sw=System.Diagnostics.Stopwatch.StartNew();
            var generated=RotationPlanner.Generate(room,startDate,1,14,1000+count);sw.Stop();
            var f=Fairness.Measure(generated);
            Assert(generated.IsValid() && f.Count==count && f.All(x=>x.Partners+x.Alone==14 && x.Alone<=count%2) &&
                f.Sum(x=>x.Alone)==(count%2)*14,"14 periods, no repeated partners, balanced solo n="+count);
            var line=string.Join(",",count,14,f.Min(x=>x.Partners),f.Max(x=>x.Partners),f.Max(x=>x.Alone),f.Min(x=>x.Rows),f.Max(x=>x.Rows),f.Min(x=>x.Cols),f.Max(x=>x.Cols),f.Min(x=>x.Places),f.Max(x=>x.SameRow),f.Max(x=>Math.Abs(x.Left-x.Right)),f.Max(x=>Math.Abs(x.Front-x.Back)),sw.ElapsedMilliseconds);
            csv.Add(line);Console.WriteLine("STATS "+line);
        }
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"fairness.csv"),csv);
        foreach(int count in new[]{1,2,3,40,45,46,48,49,50}){
            var room=Build(count,count>48?7:6);
            var all=RotationPlanner.Generate(room,startDate,1,count%2==0?count-1:count,902);
            Assert(all.IsValid()&&Fairness.Measure(all).All(x=>x.Partners==count-1 && x.Alone==count%2),"complete round robin n="+count);
        }
        for(int i=0;i<24;i++){
            int count=rng.Next(40,51);
            var room=Build(count,7);
            room=room with {UnavailableSeats=Enumerable.Range(0,56).OrderBy(_=>rng.Next()).Take(rng.Next(1,57-count)).Select(x=>new SeatId(x/8,x%8)).ToHashSet()};
            var generated=RotationPlanner.Generate(room,startDate,2,8,rng.Next());
            if(!generated.IsValid() || !generated.Matches(room) || !Fairness.Measure(generated).All(x=>x.Partners+x.Alone==8))throw new Exception("holes");
        }
        Assert(true,"24 blocked layouts: no invalid seats, duplicates or repeated mates");
        foreach(int count in new[]{45,46,49,50}){
            var segmentedDir=Path.Combine(dir,"segments"+count);
            var segments=new ClassroomStore(segmentedDir);
            var segmentRoom=Build(count,count>48?7:6);
            var fullCycle=new List<SeatingPlan>();
            int total=count%2==0 ? count-1 : count;
            segments.Save(segmentRoom);
            while(fullCycle.Count<total){
                var day=startDate.AddDays(fullCycle.Count*7);
                int span=Math.Min(14,total-fullCycle.Count);
                var next=RotationPlanner.Generate(segments.Current,day,1,span,314+fullCycle.Count);
                if(segments.Confirm(segments.Current,next,day)!=null)throw new Exception("segment write failed");
                for (int w=1;w<span;w++)segments.CheckDate(day.AddDays(7*w));
                fullCycle.AddRange(next.Periods);
                segments=new ClassroomStore(segmentedDir);
                if(segments.Current.Rotation?.Applied!=span-1)throw new Exception("stale segment");
            }
            var combined=segments.Current.Rotation!.Schedule with {Periods=fullCycle};
            Assert(combined.IsValid() && Fairness.Measure(combined).All(x=>x.Partners==count-1 && x.Alone==count%2),"partial plans continue across restarts without repeated partners n="+count);
        }
        var rotationDir=Path.Combine(dir,"rotation");
        var rotating=new ClassroomStore(rotationDir);
        rotating.Save(c45);
        var origin=rotating.Current.CurrentPlan!;
        var scheduled=RotationPlanner.Generate(rotating.Current,startDate,1,14,1234);
        Assert(rotating.Confirm(rotating.Current,scheduled,startDate.AddDays(-5))==null && rotating.Current.CurrentPlan!.Id==origin.Id && rotating.Current.Rounds.Count==0,"future schedule does not run early");
        Assert(rotating.CheckDate(startDate)==null && rotating.Current.Rotation!.Pending==0 && rotating.Current.Backups.Single().Plan.Id==origin.Id && rotating.Current.CurrentPlan!.Id==scheduled.Periods[0].Id,"activate and snapshot exactly on anchor");
        rotating=new ClassroomStore(rotationDir);
        var same=rotating.Current;
        Assert(rotating.CheckDate(startDate.AddDays(6))==null && ReferenceEquals(same,rotating.Current) && same.Rounds.Count==1 && same.Rotation!.Pending==0,"reboot before reveal does not redraw or mark announced");
        rotating.Announce(Guid.NewGuid(),0);
        Assert(rotating.Current.Rotation!.Pending==0,"stale animation completion ignored");
        rotating.Announce(scheduled.Id,0);
        rotating=new ClassroomStore(rotationDir);
        Assert(rotating.Current.Rotation!.Announced==0 && rotating.Current.Rotation.Pending==null && rotating.Current.Rounds.Count==1 && rotating.Current.CurrentPlan!.Assignments.SequenceEqual(scheduled.Periods[0].Assignments),"announce persists without changing any seats or history");
        rotating.CheckDate(startDate.AddDays(7));
        rotating.CheckDate(startDate.AddDays(38));
        rotating.Announce(scheduled.Id,1);
        Assert(rotating.Current.Rounds.Count==3 && rotating.Current.Rotation!.Applied==5 && rotating.Current.Rotation.Pending==5 && rotating.Current.CurrentPlan!.Id==scheduled.Periods[5].Id,"missed weeks skip to latest and only latest is pending");
        var adjustment=new SeatEditor(rotating.Current);
        adjustment.Tap(new SeatId(0,0));adjustment.Tap(new SeatId(0,1));
        rotating.Save(adjustment.Draft);
        rotating.CheckDate(startDate.AddDays(36));rotating.CheckDate(startDate.AddDays(41));
        Assert(rotating.Current.Rotation!.LockedPeriod==5 && rotating.Current.CurrentPlan!.Id==adjustment.Draft.CurrentPlan!.Id && rotating.Current.Rounds.Count==3,"manual lock within current period");
        rotating.CheckDate(startDate.AddDays(42));
        Assert(rotating.Current.Rotation!.LockedPeriod==null && rotating.Current.CurrentPlan!.Id==scheduled.Periods[6].Id,"manual lock expires on next boundary");
        Assert(rotating.Restore()==null && rotating.Current.CurrentPlan!.Assignments.SequenceEqual(adjustment.Draft.CurrentPlan!.Assignments) && rotating.Current.Rounds.Count==4,"restore previous seats without extra round");
        rotating.Pause(true,startDate.AddDays(43));rotating.CheckDate(startDate.AddDays(57));
        Assert(rotating.Current.Rotation!.Applied==6,"pause freezes active period");
        rotating.Pause(false,startDate.AddDays(57));
        Assert(rotating.Current.Rotation!.Applied==8,"resume catches up without drifting");
        for(int w=9;w<14;w++) rotating.CheckDate(startDate.AddDays(w*7));
        rotating.CheckDate(startDate.AddDays(820));
        Assert(rotating.Current.Rotation!.Applied==13 && rotating.Current.CurrentPlan!.Id==scheduled.Periods.Last().Id && rotating.Current.Backups.Count==10 && rotating.Current.Rounds.Count==5,"hold last forever, cap 10 backups and 5 rounds");
        var lastPeriod=rotating.Current;
        var expired=startDate.AddDays(820);
        Assert(rotating.Current.Rotation!.Describe(lastPeriod,expired).Contains("计划已结束") &&
            rotating.CheckDate(expired.AddDays(60))==null && ReferenceEquals(lastPeriod,rotating.Current),"expired plan reminds teacher and stays unchanged");
        var unlimited=RotationPlanner.Generate(c45,startDate,2,52,904);
        Assert(unlimited.IsValid() && Fairness.Measure(unlimited).All(x=>x.Partners==44 && x.Alone is 1 or 2),"52-period plan includes all possible partners");
        var brokenOrder=unlimited with {NextPairing=Enumerable.Repeat(c45.Students.First().Id,45).ToList()};
        Assert(!brokenOrder.IsValid(),"corrupt continuation order refused");
        Assert(unlimited.Periods.Zip(RotationPlanner.Generate(c45,startDate,2,52,904).Periods).All(p=>p.First.Assignments.SequenceEqual(p.Second.Assignments)),"same seed and inputs reproduce a 52-period assignment");
        using(var stop=new CancellationTokenSource()){
            stop.Cancel();
            try{RotationPlanner.Generate(c45,startDate,1,14,123,stop.Token);throw new Exception("not canceled");}
            catch(OperationCanceledException){Assert(true,"cancel preview safely");}
        }
        var bi=RotationPlanner.Generate(rotating.Current,startDate,2,6,3);
        rotating.Confirm(rotating.Current,bi,startDate.AddDays(13));
        Assert(rotating.Current.Rotation!.Applied==0,"biweekly day 13");
        rotating.CheckDate(startDate.AddDays(14));
        Assert(rotating.Current.Rotation!.Applied==1,"biweekly day 14");
        var changed=c45 with {Rows=7};
        Assert(rotating.Save(changed)==null && rotating.Current.Rotation!.Paused && rotating.Pause(false,startDate.AddDays(40))!=null,"layout mismatch pauses and blocks stale schedule");
        Assert(new ClassroomStore(rotationDir).Current.Rotation!.Paused,"incompatible schedule safe after restart");
        var m5Dir=Path.Combine(dir,"m5");
        Directory.CreateDirectory(m5Dir);
        File.Copy(args[5],Path.Combine(m5Dir,"classroom.json"));
        var m6=new ClassroomStore(m5Dir);
        Assert(m6.Current.SchemaVersion==5 && m6.Current.Students.Count==45 && m6.Current.FixedSeats.Count==0,"M5 migration");
        var samplePin=new SeatEditor(m6.Current);
        var frontPin=new SeatId(0,0);
        samplePin.ToggleFixed(frontPin);
        samplePin.Shuffle(rng);
        var kept=samplePin.Draft.FixedSeats.Single();
        Assert(samplePin.Draft.CurrentPlan!.Assignments.Contains(kept) && samplePin.Tap(frontPin).Contains("固定"),"pin survives random shuffle and rejects manual edit");
        var groupPin=new Grouping(samplePin.Draft);
        for(int j=0;j<45;j++)groupPin.Assign(j,j%groupPin.Groups.Count);
        samplePin.ChangeGroups(groupPin.Build(),true,rng);
        Assert(samplePin.Draft.CurrentPlan!.Assignments.Contains(kept),"pin survives group rebalance");
        Assert(m6.Save(samplePin.Draft)==null && m6.SaveNamed("考试")==null && m6.SaveNamed("考试")!=null,"save, reject duplicate name");
        var testPlan=RotationPlanner.Generate(m6.Current,startDate,1,14,923);
        Assert(testPlan.Periods.All(p=>p.Assignments.Contains(kept)) && testPlan.Matches(m6.Current) && testPlan.IsValid(),"pin survives weekly schedule");
        Assert(m6.Confirm(m6.Current,testPlan,startDate)==null && m6.Current.SavedPlans.Count==1 && m6.CheckDate(startDate.AddDays(42))==null,"keep named plans across confirmation");
        var here=m6.Current;
        Assert(m6.Activate(here.SavedPlans[0])==null && m6.Current.Rotation!.LockedPeriod==6 && m6.Current.Rounds.Count==here.Rounds.Count,"load as current-period manual");
        Assert(m6.CheckDate(startDate.AddDays(49))==null && m6.Current.CurrentPlan!.Id==testPlan.Periods[7].Id,"activation keeps next rotation");
        var reedit=new SeatEditor(m6.Current);
        reedit.ToggleFixed(frontPin);reedit.Undo();
        Assert(reedit.Draft.FixedSeats.Count==1,"undo pin");
        reedit.ToggleFixed(frontPin);
        Assert(m6.Save(reedit.Draft)==null && m6.Current.Rotation!.Paused && m6.Pause(false,startDate)!=null,"pin changes pause stale schedule");
        var restored5=new ClassroomStore(m5Dir);
        Assert(restored5.Current.SavedPlans.Count==1 && restored5.Current.Rotation!.Paused,"restart and pin changes");
        Assert(restored5.RemoveNamed(here.SavedPlans[0].Id)==null && restored5.Current.SavedPlans.Count==0,"delete named");
        var archive=ClassroomStore.ReadBackup(ClassroomStore.Export(here));
        Assert(restored5.ReplaceFromBackup(archive)==null && restored5.Current.Rotation!.Paused && restored5.Current.SavedPlans.Count==1 && restored5.Current.FixedSeats.Single()==kept,"backup restore paused with fixed seats, history and saved plans");
        try {ClassroomStore.ReadBackup("{}"u8.ToArray());throw new Exception("invalid backup");}catch(FormatException){Assert(true,"invalid backup rejected");}
        var grid=here.DisplaySeats();
        var tsv=string.Join("\n",Enumerable.Range(0,6).Select(r=>string.Join("\t",Enumerable.Range(0,8).Select(c=>grid.GetValueOrDefault(new SeatId(r,c))?.Name??""))));
        Assert(ClassroomStore.ReadGrid(here,tsv).Assignments.ToHashSet().SetEquals(here.CurrentPlan!.Assignments),"custom grid import");
        try {ClassroomStore.ReadGrid(here,"林夏\t林夏");throw new Exception("duplicate");}catch(FormatException){Assert(true,"bad grid rejected");}
        for(int trial=0;trial<84;trial++){
            int n=trial<6?trial+1:rng.Next(40,51);
            var world=Build(n,7);
            var pinBlocked=Enumerable.Range(0,56).OrderBy(_=>rng.Next()).Take(rng.Next(57-n)).Select(v=>new SeatId(v/8,v%8)).ToHashSet();
            var editor6=new SeatEditor(world with {UnavailableSeats=pinBlocked});
            var fixedN=trial<6?n:rng.Next(1,n+1);
            foreach(var key in editor6.Draft.DisplaySeats().Keys.OrderBy(_=>rng.Next()).Take(fixedN).ToArray())editor6.ToggleFixed(key);
            editor6.Shuffle(rng);
            var pinned=editor6.Draft;
            var res=RotationPlanner.Generate(pinned,startDate,1,6,rng.Next());
            if(!res.IsValid() || !res.Matches(pinned) || res.Periods.Any(p=>!pinned.RespectsFixed(p)))throw new Exception("lost pin "+trial);
        }
        Assert(true,"84 mixed fixed-seat layouts, including all fixed");
        var room48=new SeatEditor(Build(48));
        room48.ToggleFixed(new SeatId(0,0));room48.ToggleFixed(new SeatId(0,1));
        var two=RotationPlanner.Generate(room48.Draft,startDate,1,45,114);
        Assert(Fairness.Measure(two).Count(k=>k.Partners==45)==46 && Fairness.Measure(two).Count(k=>k.Places==1)==2,"48 with a fixed desk, 46 movable students each meet 45 others");
        var v6Dir=Path.Combine(dir,"m6");
        Directory.CreateDirectory(v6Dir);
        var nowFile=Path.Combine(v6Dir,"classroom.json");
        File.Copy(args[6],nowFile);
        var v1=new ClassroomStore(v6Dir);
        var old6=System.Text.Json.JsonSerializer.Deserialize<Classroom>(File.ReadAllText(args[6]))!;
        Assert(v1.Current.SchemaVersion==5 && v1.Current.Students.Count==45 &&
            v1.Current.CurrentPlan!.Id==old6.CurrentPlan!.Id && File.ReadAllText(nowFile)==File.ReadAllText(args[6]),"M6 no rewrite on open");
        Assert(v1.Current.FixedSeats.Count==2 && v1.Current.FixedSeats.SequenceEqual(old6.FixedSeats) &&
            v1.Current.SavedPlans.Single().Name=="考试安排" && v1.Current.Rotation!.Schedule.Periods.Count==14 &&
            v1.Current.Rotation.Schedule.Id==old6.Rotation!.Schedule.Id,"M6 fixed seats, saved plan and 14 periods");
        Assert(v1.SaveNamed("校内版")==null && new ClassroomStore(v6Dir).Current.SavedPlans.Count==2 &&
            File.ReadAllText(nowFile+".bak")==File.ReadAllText(args[6]),"M6 first save and previous-state backup");
        var prefsDir=Path.Combine(dir,"retry-prefs");
        Directory.CreateDirectory(Path.Combine(prefsDir,"ui.json"));
        var prefs=new DisplayPreferences(prefsDir);
        int changedCount=0;
        prefs.Changed+=()=>changedCount++;
        var hiddenPrefs=prefs.Value with {Hidden=true};
        Assert(!prefs.Update(hiddenPrefs) && !prefs.Update(hiddenPrefs) &&
            !Directory.EnumerateFiles(prefsDir,"*.tmp").Any(), "failed preference saves remain retryable and clean");
        Directory.Delete(Path.Combine(prefsDir,"ui.json"));
        Assert(prefs.Update(hiddenPrefs) && new DisplayPreferences(prefsDir).Value.Hidden &&
            changedCount==1, "identical retry persisted without duplicate notification");
        var failDir=Path.Combine(dir,"blocked-save");
        Directory.CreateDirectory(Path.Combine(failDir,"classroom.json"));
        var failedStore=new ClassroomStore(failDir);
        Assert(failedStore.Save(c45)!=null && failedStore.Current.Students.Count==0 &&
            !Directory.EnumerateFiles(failDir,"*.tmp").Any(), "failed classroom save leaves no partial roster");
        var overlap=initial with {Students=initial.ParseRoster("甲,001\n001,002")};
        try {ClassroomStore.ReadGrid(overlap,"001\t002");throw new Exception("ambiguous number");}
        catch(FormatException){Assert(true,"number matching another name is ambiguous");}
        var sameKey=initial with {Students=initial.ParseRoster("A,A\nB,2")};
        Assert(ClassroomStore.ReadGrid(sameKey,"A\t2").Assignments.Count==2,"same name and number for one student");
        try {RotationPlanner.Generate(c45,startDate,1,52,42,new CancellationToken(true));throw new Exception("cancel ignored");}
        catch(OperationCanceledException){Assert(true,"pre-cancelled rotation");}
        var sample=new ClassroomStore(args[1]);
        Assert(sample.Save(c45)==null,"synthetic demo");
    }
}

