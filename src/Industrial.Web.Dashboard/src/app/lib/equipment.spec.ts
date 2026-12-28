import { describe, expect, it } from 'vitest';
import { summarizeEquipment } from './equipment';
import { makeEvent } from './telemetry.fixture';

describe('summarizeEquipment', () => {
  it('returns one row per device sorted by id', () => {
    const summaries = summarizeEquipment([makeEvent('EQ-2', 1), makeEvent('EQ-1', 1)]);
    expect(summaries.map((s) => s.equipmentId)).toEqual(['EQ-1', 'EQ-2']);
  });

  it('counts points and reports the latest temperature and sequence', () => {
    const summaries = summarizeEquipment([makeEvent('EQ-1', 1, 90), makeEvent('EQ-1', 2, 95.25)]);
    expect(summaries).toHaveLength(1);
    expect(summaries[0].count).toBe(2);
    expect(summaries[0].lastTemperature).toBe(95.25);
    expect(summaries[0].lastSequence).toBe(2);
    expect(summaries[0].gaps).toBe(0);
  });

  it('counts sequence jumps as gaps regardless of arrival order', () => {
    const summaries = summarizeEquipment([
      makeEvent('EQ-1', 1),
      makeEvent('EQ-1', 5),
      makeEvent('EQ-1', 3),
    ]);
    expect(summaries[0].gaps).toBe(2);
  });

  it('shows the newest reading when the emulator resets its counter', () => {
    const restart = { ...makeEvent('EQ-1', 1, 80), OccurredAt: '2026-01-01T00:01:00Z' };
    const [device] = summarizeEquipment([restart, makeEvent('EQ-1', 50, 245)]);
    expect(device.lastTemperature).toBe(80);
    expect(device.lastSequence).toBe(1);
    expect(device.gaps).toBe(0);
  });
});
