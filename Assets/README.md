## Training station pause

- Pick a mode and difficulty, then hold your guard to calibrate and start.
- Leaving during a run pauses it and restores your avatar height. Brief movement outside the area is tolerated (default exit grace: 1.5 seconds).
- Return to see two punch pads: **CONTINUE** and **QUIT**, not mode selection. The game stays paused until you choose, with no timeout.
- **CONTINUE** recalibrates your guard and resumes the same run, mode, and difficulty. **QUIT** discards the unfinished run and returns to mode selection.
- Leaving during resume calibration keeps the run paused. Avatar changes also require fresh calibration before resuming.
- Reaction and Slip Gate preserve remaining run time and return through their ready phase. Combo replays the interrupted combo without charging another try.

### Pause checks

In Unity, run **Tools > Boxing > Run Station Pause Checks** for pause choices, pad labels, interrupted calibration, and quitting. For VR behavior, also verify:

1. Start each mode, step out beyond the exit grace, and check that scoring/hazards stop and avatar height is restored.
2. Stay out for longer than 60 seconds, then return: only Continue/Quit should appear. Waiting or holding guard alone must neither resume nor discard the run.
3. Punch Continue, hold guard through calibration, and confirm the same run resumes. Step out during calibration and return: the Continue/Quit choice should appear again with progress retained.
4. Punch Quit: mode selection should return immediately, with all three mode labels restored. Picking the previous mode should start a fresh run.
5. Change avatar during a run: confirm Continue/Quit appears and Continue recalibrates before resuming. Desktop players must not automatically start a run.

## Boxing ring pause menu

- Inside the ring arena, holding the right stick down opens **GAME PAUSED** instead of the gym hand menu. Hold again or choose **RESUME** to continue. Desktop uses the same B shortcut as the hand menu.
- **LEAVE TO TRAINING ROOM** ends the run, restores movement/avatar height, and returns to the gym ring.
- **RESTART ROOM CALIBRATION** captures a fresh room at the current calibrated height. The run stays paused through capture and the arena reveal; FINISH locks the room and resumes after the reveal. The old saved room is only replaced when the new one is locked.
- Setup ignores the menu shortcut so it cannot bypass calibration. The panel supports the existing laser/click and hand-hold pads; restarting requires the longer hand hold.
- `RingArenaSession.game` is currently unassigned in the scene. When adding ring gameplay, handle `_OnRingGameStart`, `_OnRingGamePause`, `_OnRingGameResume`, and `_OnRingGameEnd`. Pause must freeze game timers, scoring, hazards and pending callbacks; resume must retain progress (do not use global `Time.timeScale`). End is sent even when leaving while paused or recalibrating.

### Ring menu checks

Run **Tools > Boxing Ring > Run Menu Checks** in Unity for state/label/cleanup checks. In VR Build and Test, verify:

1. The gym still opens its normal hand menu. Entering the arena closes an already-open gym menu; holding during setup does not open either menu.
2. After the reveal, hold the right stick down: only the ring pause panel appears. Keep holding: it must not toggle repeatedly. Release and hold again, or press RESUME, to continue.
3. Check all three pads by laser and by holding either hand in them. A brief touch must not restart calibration.
4. Restart room calibration: the view goes black with the setup panel/walls visible. Lock a different outline and check the arena reveal completes before gameplay resumes, without starting a new run.
5. Leave/respawn while paused, capturing, or revealing: no menu/black shell remains, movement and height are restored. Re-enter and check the saved room confirmation still works.
6. With gameplay assigned, leave the menu open for longer than a round: no timer, score, or hazard should advance. Resume should continue the same run.

## Credits

- Night Sky: https://gitlab.com/janmroz97/stars-skybox-shader

- Player Only Mirror: https://booth.pm/en/items/2685621
- QvPen: https://booth.pm/en/items/1555789
- VizVid Player: https://booth.pm/en/items/5056077
- Unity Grass: https://www.youtube.com/watch?v=IjfBlUtJF_0
- Postprocessing: https://gitlab.com/s-ilent/SCSS/-/wikis/Other/Post-Processing
- SFX: https://soundeffect-lab.info/
- Materials: https://freestylized.com/
- Auto Adjust Chair: https://booth.pm/en/items/3052333
