using BTM.Core;

// No system probes or application references. Never export a grant or use a real PID.
internal static class Replay
{
    internal static int Run(OfflineProfile p, string[] routes)
    {
        int checks = 0;
        void Check(bool value)
        {
            if (!value) throw new InvalidDataException();
            checks++;
        }
        void Deny(Action attempt)
        {
            try { attempt(); }
            catch (InvalidOperationException) { checks++; return; }
            throw new InvalidDataException();
        }
        DeskApproval Grant(DeskAction action, DeskPin[] live)
        {
            var a = new DeskApproval(p, "synthetic", action, live);
            a.Claim(p, "synthetic", action);
            return a;
        }
        var tree = p.Tree;
        Check(routes.Length > 0 && routes.Distinct().Count() == routes.Length);
        foreach (string route in routes)
            Check(route switch
            {
                "close" => !p.ManualClose,
                "guided" or "operator" => true,
                "menu" => p.MenuExit.Length != 0,
                "residual" => p.Residual.Length != 0,
                "parent" => p.Pair != null,
                "service-check" => p.Service != null,
                "launcher" => p.TrackLauncher,
                "root" => tree != null,
                "peer" => tree?.PeerMarker != null,
                "document" => tree?.DocumentSwitch != null,
                _ => false
            });
        Check(routes.Contains("residual") == (p.Residual.Length != 0) && routes.Contains("launcher") == p.TrackLauncher &&
            routes.Contains("root") == (tree != null) && routes.Contains("peer") == (tree?.PeerMarker != null) &&
            routes.Contains("document") == (tree?.DocumentSwitch != null) && routes.Contains("parent") == (p.Pair != null) &&
            routes.Contains("service-check") == (p.Service != null));
        if (p.Service != null)
        {
            Check(ServiceBoundary.Inactive(true, true, "Stopped", 0));
            Check(!ServiceBoundary.Inactive(true, true, "Running", 10));
            Check(!ServiceBoundary.Inactive(false, true, "Stopped", 0));
            Check(!ServiceBoundary.Inactive(true, false, "Stopped", 0));
        }
        if (p.Pair is { } pair)
        {
            DeskPin[] group = [new(1, 11, pair.Parent, 0, 0, 9), new(2, 12, pair.Reporter, 0, 0, 1), new(3, 13, p.Residual, 0, 0, 9)];
            var approval = Grant(DeskAction.FinishParent, group);
            Check(approval.ConsumeParent(group, () => true) == group[0]);
            Deny(() => approval.ConsumeParent(group, () => true));
            Deny(() => Grant(DeskAction.FinishParent, group).ConsumeParent(group, () => false));
            Deny(() => Grant(DeskAction.FinishParent, group).ConsumeParent([group[0], group[1] with { Parent = 3 }, group[2]], () => true));
            Check(pair.Select(p, group[..2]) == null);
            Check(pair.Select(p, [group[0], group[1], group[2] with { Parent = 0 }]) == null);
            Check(pair.Select(p, [group[0], group[1], group[2] with { Parent = 1 }]) == null);
        }
        var main = new DeskPin(10, 100, p.Images[0].File, 101, 11);
        var again = main with { Created = 200 };
        var hidden = main with { Window = 0, WindowThread = 0 };
        Check(DeskReview.Follow(p, [main], [hidden]) == ManualStep.Wait);
        Check(DeskReview.Follow(p, [main], null) == ManualStep.Wait);
        Check(DeskReview.Follow(p, [main], [again]) == ManualStep.Stop);
        Check(DeskReview.Follow(p, [main], []) == ManualStep.Recheck);
        void WrongClaim(OfflineProfile profile, string folder, DeskAction action)
        {
            var ticket = new DeskApproval(p, "synthetic", DeskAction.CloseWindow, [main]);
            Deny(() => ticket.Claim(profile, folder, action));
            Deny(() => ticket.Claim(p, "synthetic", DeskAction.CloseWindow));
            Deny(() => ticket.Consume([main]));
        }
        WrongClaim(p with { }, "synthetic", DeskAction.CloseWindow);
        WrongClaim(p, "different", DeskAction.CloseWindow);
        WrongClaim(p, "synthetic", DeskAction.RequestExit);
        var claimed = Grant(DeskAction.CloseWindow, [main]);
        Deny(() => claimed.Claim(p, "synthetic", DeskAction.CloseWindow));
        Deny(() => claimed.Consume([main]));
        var grant = Grant(DeskAction.CloseWindow, [main]);
        if (p.ManualClose) Deny(() => grant.Consume([main]));
        else grant.Consume([main]);
        Deny(() => grant.Consume([main]));
        foreach (var change in new DeskPin[][] { [], [again], [hidden], [main with { Window = 202 }],
            [main with { WindowThread = 12 }], [main, again with { Id = 11 }] })
        {
            var stale = Grant(DeskAction.CloseWindow, [main]);
            Deny(() => stale.Consume(change));
            Deny(() => stale.Consume([main]));
        }
        Deny(() => Grant(DeskAction.CloseWindow, [hidden]).Consume([hidden]));
        Check(DeskApproval.InTime(59999) && !DeskApproval.InTime(60000) && !DeskApproval.InTime(-1));
        foreach (var action in Enum.GetValues<DeskAction>())
        {
            var stale = p with { ReviewedVersion = p.Version + ".changed" };
            bool refused = false;
            try { _ = new DeskApproval(stale, "synthetic", action, [main]); }
            catch (InvalidDataException) { refused = true; }
            Check(refused);
        }
        var menu = Grant(DeskAction.RequestExit, [main]);
        void Invoke() => menu.ConsumeMenu([main], main.Id, main.Window, main.WindowThread);
        if (p.MenuExit.Length > 0)
        {
            Invoke();
            Deny(Invoke);
            var popup = main with { Window = 303 };
            Grant(DeskAction.RequestExit, [main]).ConsumeMenu([popup], main.Id, popup.Window, 11, 11);
            Deny(() => Grant(DeskAction.RequestExit, [main]).ConsumeMenu([popup], main.Id, popup.Window, 11, 0));
            var unrelated = Grant(DeskAction.RequestExit, [main]);
            Deny(() => unrelated.ConsumeMenu([main], main.Id, popup.Window, 12, 11));
            Check(!DeskApproval.SameElement([1], [2], [1], [3]));
        }
        else Deny(Invoke);
        var residual = hidden with { File = p.Residual == "" ? main.File : p.Residual };
        void Finish(bool independent) => Grant(DeskAction.FinishResidual, [residual]).ConsumeResidual([residual], () => independent);
        if (p.Residual != "")
        {
            Check(DeskReview.Follow(p, [main, residual with { Id = 11 }], [residual with { Id = 11 }]) == ManualStep.Recheck);
            Finish(true);
            Deny(() => Finish(false));
            Check(!DeskApproval.CanFinish(p, [residual, again]) && !DeskApproval.CanFinish(p, [residual with { Created = 0 }]));
            Deny(() => Grant(DeskAction.FinishResidual, [residual]).ConsumeResidual([residual with { Created = 101 }], () => true));
        }
        else Deny(() => Finish(true));
        var child = again with { Id = 11 };
        void Launcher(int parent, DeskPin closed) => Grant(DeskAction.FinishLauncher, [hidden]).ConsumeLauncher([hidden], hidden, closed, parent);
        if (p.TrackLauncher)
        {
            Launcher(hidden.Id, child);
            Deny(() => Launcher(99, child));
            Deny(() => Launcher(hidden.Id, child with { Created = hidden.Created }));
        }
        else Deny(() => Launcher(hidden.Id, child));
        if (tree != null)
        {
            var editor = main with { File = tree.Worker, Parent = 1 };
            var root = new DeskPin(20, 200, tree.Root, 0, 0, editor.Id);
            var worker = new DeskPin(30, 300, tree.Worker, 0, 0, root.Id);
            var plugin = new DeskPin(40, 400, tree.Plugin, 0, 0, worker.Id);
            var helper = new DeskPin(50, 500, tree.Worker, 0, 0, editor.Id);
            DeskPin[] group = [root, worker, plugin];
            DeskPin Target(DeskPin[] now, DeskPin[]? seen = null, bool document = false) =>
                Grant(DeskAction.FinishTreeRoot, now).ConsumeTree(now, seen, document);
            Check(Target(group) == root);
            Deny(() => Target([root, plugin]));
            Deny(() => Target([root, worker with { Created = 100 }]));
            Deny(() => Target([.. group, editor]));
            if (tree.PeerMarker != null)
            {
                DeskPin[] peers = [root, worker with { Parent = editor.Id }, plugin];
                DeskPin[] seen = [editor, .. peers];
                Check(Target(peers, seen) == root);
                Deny(() => Target(peers));
                Deny(() => Target([root], seen));
                Deny(() => Target(peers, seen, true));
            }
            if (tree.DocumentSwitch != null)
            {
                DeskPin[] seen = [editor, helper, .. group];
                Check(Target(group, seen, true) == root);
                Deny(() => Target(group, null, true));
                Deny(() => Target(group, [editor, .. group], true));
                Deny(() => Target([helper, .. group], seen, true));
                Deny(() => Target([root with { Created = 201 }, worker], seen, true));
                Deny(() => Target(group, seen));
            }
        }
        Check(DeskReview.Compare([main], [], [], 5200) == DeskOutcome.TwiceEmpty);
        Check(DeskReview.Compare([main], [hidden], [], 5200) == DeskOutcome.LateExit);
        Check(DeskReview.Compare([main], [hidden], [hidden], 5200) == DeskOutcome.Remaining);
        Check(DeskReview.Compare([main], [again], [], 5200) == DeskOutcome.Changed);
        Check(DeskReview.Compare([main], [], [main], 5200) == DeskOutcome.Changed);
        Check(DeskReview.Compare([main], [], null, 5200) == DeskOutcome.Incomplete);
        Check(DeskReview.Compare([main], null, [], 5200) == DeskOutcome.Incomplete);
        Check(DeskReview.Compare([main], [], [], 4999) == DeskOutcome.Incomplete);
        var run = new ObservationRun();
        StudyPoint Point(int t, params ObservedProcess[] ps) => new(DateTimeOffset.UnixEpoch.AddSeconds(t), ps, true, null, p.Version);
        var visible = new ObservedProcess(10, 100, 1, Role.Main, "main", 0, 0, true);
        run.Add(Point(0)); run.Add(Point(1, visible)); run.Add(Point(2)); run.Add(Point(6));
        Check(!run.Finished);
        run.Add(Point(7));
        Check(run.Finished);
        run.Add(Point(8, visible with { Created = 200 }));
        Check(!run.Finished && run.Clue == StartClue.Reopened);
        run.Add(Point(9) with { Complete = false });
        Check(run.Phase == RunPhase.Interrupted);
        return checks;
    }
}
