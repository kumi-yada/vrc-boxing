# Punch detection checks

Run **Tools > Boxing > Run Punch Detection Checks** in Unity. The checks cover
straight/rising punches, mirrored hooks, uppercuts, pre-contact history sampling,
history age limits, crowded colliders, and thin-box/sphere overlap distances.
They can also run with `-batchmode -executeMethod PunchDetectionChecks.Run` in
the full Unity project. They do not replace UdonSharp compilation or VR testing.

## VR regression checklist

The detector is shared by every mode, so check Combo Cutter and the other
punchable targets after compiling UdonSharp:

- Land left and right straights, including a naturally rising jab; then land
  clear sideways hooks and steep uppercuts. Verify wrong-hand and clearly
  wrong-type punches still fail the combo.
- Hold a scored fist inside the zone for more than 0.25 seconds, then withdraw
  it slowly and quickly. Neither withdrawal should score or break the next step.
- Throw another punch with that hand after fully leaving the zone. It should
  register normally, including after a slow withdrawal.
- Repeat fast combinations and thin-pad hits at low and high frame rates.
- Verify slow touches are ignored and difficulty speed thresholds still apply.
- Check the bag and other stations for missed hits or duplicate impacts.

## Target shape

Combo Cutter currently uses a 34 x 30 x 6 cm trigger box, not a zero-thickness
plane. Keep it when a clear, flat aiming area is desired. The detector sweeps a
10 cm fist radius through it, so it already has contact tolerance.

A sphere can be more forgiving for multi-angle hooks and uppercuts, but also
accepts contact around its sides/back and changes reach and timing. It does not
fix punch classification. If testing a sphere later, align its front surface
with the current pad's front surface rather than keeping only the same center.
The fixes here preserve the existing target geometry and scoring rules, except
that uppercuts now require upward motion to dominate horizontal motion.
