## Training station pause

- Pick a mode and difficulty, then hold your guard to calibrate and start.
- Leaving during a run pauses it and restores your avatar height. Brief movement outside the area is tolerated (default exit grace: 1.5 seconds).
- Return before the pause expires (default: 60 seconds) to automatically recalibrate and resume the same mode and difficulty. No pad selection is needed; the mode's board stays visible.
- Leaving during resume calibration keeps the run paused. Avatar changes also require fresh calibration before resuming.
- Once the pause expires, the unfinished run is discarded and mode selection returns. To change modes during a break, let the pause expire first.
- Reaction and Slip Gate preserve remaining run time and return through their ready phase. Combo replays the interrupted combo without charging another try.

### Pause checks

In Unity, run **Tools > Boxing > Run Station Pause Checks** for board/menu state, interrupted calibration, and timeout checks. For VR behavior, also verify:

1. Start each mode, step out beyond the exit grace, and check that scoring/hazards stop and avatar height is restored.
2. Return within 60 seconds: no mode/difficulty pads should appear. Hold guard through calibration and confirm the same run resumes.
3. Step out during resume calibration, then return and confirm progress is still retained.
4. Stay out for 60 seconds: mode selection should return and picking the previous mode should start a fresh run.
5. Change avatar during a run: confirm recalibration precedes resuming. Desktop players must not automatically start a run.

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
