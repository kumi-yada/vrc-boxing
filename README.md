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
