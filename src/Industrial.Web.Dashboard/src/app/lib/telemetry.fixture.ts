import type { TelemetryEvent } from '../models/telemetry';

export function makeEvent(equipmentId: string, sequence: number, temp = 90): TelemetryEvent {
  return {
    MessageId: `${equipmentId}-${sequence}`,
    EquipmentId: equipmentId,
    SequenceNumber: sequence,
    OccurredAt: new Date(Date.UTC(2026, 0, 1, 0, 0, sequence)).toISOString(),
    ReceivedAt: new Date(Date.UTC(2026, 0, 1, 0, 0, sequence)).toISOString(),
    EngineTemperature: temp,
    OilPressure: 40,
  };
}
