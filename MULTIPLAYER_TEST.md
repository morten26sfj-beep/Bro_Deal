# Bro_Deal multiplayer test checklist

Use a fresh run you can discard. Start with two players. A hosts and B joins. Leave boxes unchecked until you observe the expected result on both machines.

## Before inviting anyone

- [ ] Match the game version, BaseLib version and enabled mods. The manifest requires BaseLib 3.4.9 or later.
- [ ] Copy the same Bro_Deal.dll, Bro_Deal.pck and Bro_Deal.json into each player's mods/Bro_Deal folder. Restart the game. Check that both manifests show `v0.1.0-alpha`. Local rebuilds can share a version number.
- [ ] On each fresh launch, check the game log for one initializer call for Bro_Deal.BroDeal and none for Bro_Deal.Bro_DealCode.MainFile. Check for scene, script and Harmony errors.
- [ ] In singleplayer, confirm TRADE stays hidden.

Compare the SHA-256 hashes for all three files on both machines. Run the appropriate command from the installed `mods/Bro_Deal` folder.

**Linux**

```bash
sha256sum Bro_Deal.dll Bro_Deal.pck Bro_Deal.json
```

**Windows PowerShell**

```powershell
Get-FileHash -Algorithm SHA256 -Path Bro_Deal.dll,Bro_Deal.pck,Bro_Deal.json
```

## Reading the trade log

Find the trade ID on the invitation line, then search for that number in each player's log. P1 is the inviter and P2 is the recipient, regardless of who hosts. The host reports how many peers are ready, including itself. A client that rejects the readiness check logs its local reason.

A successful exchange should show one `Applied trade` entry per machine with the same ID. If you see `Exchange starting` without that entry, check the next lines for a failed command or recovery attempt. A local success message only confirms that machine's inventory.

## First two-player run

Choose different characters. Start in a noncombat room, then collect two different eligible relics, one per player. Starter relics do not qualify.

- [ ] Both players see one TRADE button between Deck and Pause. Open the window and check that each sees the other player's name.
- [ ] A invites B with B's window closed. Only B sees the badge. B opens the window, presses Escape and reopens it. The invitation remains and the pause menu stays closed.
- [ ] B declines. Both players can invite again. Reverse roles and accept. The badge clears.
- [ ] Check that the selector excludes starter relics, duplicates the recipient already owns, and character-specific relics between different characters. Check the empty-list message if applicable.
- [ ] Both offer a relic. A confirms. B changes their offer if another is available. Both confirmations must reset. Cancel before the second confirmation. Neither inventory changes.
- [ ] Start a new trade. Record both inventories, including visible counters. Both offer and confirm. Each player loses exactly their offered relic and gains exactly the other one. Compare both players' inventories on both machines.
- [ ] Find exactly one `[Bro_Deal] Applied trade` entry with the same trade ID on each machine. Check for errors, recovery warnings and desync messages. Continue through another room and combat, then compare inventories again.

## Timing and cleanup

Run these separately after the basic exchange passes. Record who clicked first.

- [ ] Invite each other simultaneously. Only one invitation survives on both screens.
- [ ] Have B cancel as A confirms. Both machines must agree on either cancellation with no changes or one complete exchange.
- [ ] Leave a room with an unconfirmed offer. The window closes, combat hides TRADE and the next noncombat room has no stale trade.
- [ ] Repeat near the final confirmation. Check both logs and inventories even if a window closes. A local success message alone cannot prove agreement.
- [ ] Disconnect B before both confirm. A has no pending session. Rejoin if supported and check that a new invitation works.
- [ ] End the run and start another. Check for stale offers, duplicate buttons or duplicate notifications.
- [ ] In a same-character run, verify an eligible character-specific relic can be offered when the recipient lacks it. Repeat with a duplicate and verify it is excluded.

## Three players, when available

- [ ] B and C trade while host A observes. Verify the same trade ID and inventory outcome on all three machines. A's own inventory stays unchanged.
- [ ] If a peer fails to respond during readiness, verify the host cancels after about 10 seconds, no inventories change and a new invitation works.

## If anything disagrees

Stop trading and save each game log before restarting. On this Linux setup the log is at `~/.local/share/SlayTheSpire2/logs/godot.log`. Search for `Bro_Deal`, the trade ID, `recovery` and `desync`. Share relevant excerpts after removing personal details.

| Run and room | Host and clients | Trade ID | Offers and click order | Expected outcome | Actual inventories per machine | Log excerpts |
|---|---|---|---|---|---|---|
| | | | | | | |
