#pragma warning disable FANTASY002 // Isolated state fixtures have no Scene lifecycle.
using System.Collections.Generic;
using System.Diagnostics;
using Fantasy;
using Game.Battle.Core;
using Game.Network;
using Game.Server;
using Game.Server.Battle;
using Game.Server.Hotfix.Battle;
using NUnit.Framework;

namespace Game.Tests;

public sealed class BattleRuntimeTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void EarliestBoundaryOperationSettlesStart(bool abortFirst)
    {
        var registry = new BattleRegistryComponent();
        var match = MakeMatch(registry, MatchStatus.Created);
        long now = Stopwatch.GetTimestamp();
        if (abortFirst)
        {
            BattleSystem.Queue(registry, _ => BattleSystem.Abort(registry, match.MatchId));
            BattleSystem.Queue(registry, t => BattleSystem.Activate(registry, match, [], t));
        }
        else
        {
            BattleSystem.Queue(registry, t => BattleSystem.Activate(registry, match, [], t));
            BattleSystem.Queue(registry, _ => BattleSystem.Abort(registry, match.MatchId));
        }
        BattleSystem.Wake(registry, now);
        Assert.That(match.Status, Is.EqualTo(abortFirst ? MatchStatus.Aborted : MatchStatus.Active));
        BattleSystem.Wake(registry, now + Stopwatch.Frequency / 20);
        Assert.That(match.State.CompletedFrame, Is.EqualTo(abortFirst ? 0 : 1));
        Assert.That(registry.Matches.Count, Is.EqualTo(1));
        TestContext.Out.WriteLine($"START-02 abortFirst={abortFirst} terminal={match.Status} frame={match.State.CompletedFrame}");
    }

    [Test]
    public void TenDueFramesCatchUpAndFirstValidInputWins()
    {
        var registry = new BattleRegistryComponent();
        var match = MakeMatch(registry, MatchStatus.Active);
        registry.Active.Add(match.MatchId);
        var first = new BattleInputBindingComponent { Match = match, Enabled = true, Seat = 0, Version = 7 };
        match.Seats[0].Binding = first;
        C2B_BattleInput In(int frame, int x, uint sequence = 1) => new()
        {
            MatchId = match.MatchId, TargetFrame = frame, InputSequence = sequence,
            Input = new BattleFrameInput { MoveX = x, UsePickupPressed = frame == 12 }
        };
        Assert.That(BattleSystem.Accept(first, In(0, 1)), Is.EqualTo(InputDisposition.OutOfWindow));
        Assert.That(BattleSystem.Accept(first, In(13, 1)), Is.EqualTo(InputDisposition.OutOfWindow));
        Assert.That(BattleSystem.Accept(first, In(1, 2)), Is.EqualTo(InputDisposition.InvalidInput));
        Assert.That(BattleSystem.Accept(first, In(1, 1)), Is.EqualTo(InputDisposition.Accepted));
        Assert.That(BattleSystem.Accept(first, In(1, -1, 2)), Is.EqualTo(InputDisposition.AlreadyReceived));
        Assert.That(BattleSystem.Accept(first, In(12, -1)), Is.EqualTo(InputDisposition.Accepted));
        long ticks = (Stopwatch.Frequency + 2) / 3;
        foreach (int expected in new[] { 4, 8, 10 })
        {
            BattleSystem.Wake(registry, ticks);
            Assert.That(match.State.CompletedFrame, Is.EqualTo(expected));
        }
        Assert.That(BattleSystem.Accept(first, In(10, 1)), Is.EqualTo(InputDisposition.OutOfWindow));
        Assert.That(BattleSystem.Advance(registry, match).Commands.Inputs[0], Is.EqualTo(default(FrameInput)));
        var chosen = BattleSystem.Advance(registry, match).Commands.Inputs[0];
        Assert.That(chosen.MoveX, Is.EqualTo(-1));
        Assert.That(chosen.UsePickupPressed, Is.True);
        TestContext.Out.WriteLine("BATTLE-01 due=10 catch-up=4,4,2; +1 and +12 accepted, +13 and completed denied; duplicate first-wins; gap no-op.");
    }

    private static BattleMatch MakeMatch(BattleRegistryComponent registry, MatchStatus status)
    {
        var config = BattleRelease.Load(out _);
        var state = BattleSimulation.CreateInitial(1, config, 9, 1);
        var match = new BattleMatch { MatchId = 1, Config = config, State = state,
            Hash = BattleStateCodec.ComputeHash(state), Registry = registry, Status = status };
        registry.Matches.Add(match.MatchId, match);
        return match;
    }
}
