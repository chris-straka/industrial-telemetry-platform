import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  computed,
  signal,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatTableModule } from '@angular/material/table';
import { isPlausibleTemperature } from '../../models/telemetry';
import { equipmentName, type EquipmentSummary } from '../../lib/equipment';

export const EQUIPMENT_COLUMNS = ['show', 'equipment', 'points', 'lastTemp', 'gaps'] as const;

/**
 * Fleet table. Visibility toggles hide chart lines only: alerts stay global
 * so unticking a noisy device can never silently hide its anomalies.
 *
 * The parent owns visibility. Device IDs are data, never form property names.
 */
@Component({
  selector: 'app-equipment-panel',
  standalone: true,
  imports: [MatCheckboxModule, MatFormFieldModule, MatInputModule, MatTableModule, ReactiveFormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (summariesSignal().length === 0) {
      <p class="empty">No equipment seen yet.</p>
    } @else {
      <div class="fleet">
        <h2>Fleet</h2>
        <mat-form-field appearance="outline" class="filter">
          <mat-label>Filter equipment</mat-label>
          <input matInput [formControl]="filter" placeholder="Site 1" aria-label="Filter equipment" />
        </mat-form-field>
        <table mat-table [dataSource]="rows()" class="equipment" aria-label="Fleet">
          <ng-container matColumnDef="show">
            <th mat-header-cell *matHeaderCellDef>Show</th>
            <td mat-cell *matCellDef="let row">
              <mat-checkbox
                [checked]="!hiddenSignal().has(row.equipmentId)"
                (change)="toggle.emit(row.equipmentId)"
                [aria-label]="'Show ' + name(row.equipmentId)"
              />
            </td>
          </ng-container>
          <ng-container matColumnDef="equipment">
            <th mat-header-cell *matHeaderCellDef>Equipment</th>
            <td mat-cell *matCellDef="let row">{{ name(row.equipmentId) }}<small>{{ row.equipmentId }}</small></td>
          </ng-container>
          <ng-container matColumnDef="points">
            <th mat-header-cell *matHeaderCellDef>Points</th>
            <td mat-cell *matCellDef="let row">{{ row.count }}</td>
          </ng-container>
          <ng-container matColumnDef="lastTemp">
            <th mat-header-cell *matHeaderCellDef>Last °C</th>
            <td mat-cell *matCellDef="let row">{{ plausible(row.lastTemperature) ? row.lastTemperature.toFixed(1) : 'Fault' }}</td>
          </ng-container>
          <ng-container matColumnDef="gaps">
            <th mat-header-cell *matHeaderCellDef>Seq gaps</th>
            <td mat-cell *matCellDef="let row">
              {{ row.gaps > 0 ? row.gaps + ' gap' + (row.gaps === 1 ? '' : 's') : '—' }}
            </td>
          </ng-container>
          <tr mat-header-row *matHeaderRowDef="columns"></tr>
          <tr
            mat-row
            *matRowDef="let row; columns: columns"
            [class.muted]="hiddenSignal().has(row.equipmentId)"
          ></tr>
        </table>
      </div>
    }
  `,
  styles: [
    `
      .fleet { overflow-x: auto; }
      h2 { margin: 0 0 12px; font-size: 1rem; }
      table, td, th, mat-label, input { font-family: var(--mat-sys-plain-font); }
      td, th { border-color: #e2e8f0; }
      th { color: #526479; font-weight: 600; }
      .filter {
        width: 100%;
        max-width: 320px;
      }
      table.equipment {
        width: 100%;
      }
      @media (max-width: 560px) {
        th, td { padding: 0 4px; font-size: 0.78rem; }
      }
      small { margin-left: 8px; color: #526479; }
      tr.muted {
        opacity: 0.55;
      }
    `,
  ],
})
export class EquipmentPanelComponent {
  readonly plausible = isPlausibleTemperature;
  readonly name = equipmentName;
  readonly summariesSignal = signal<EquipmentSummary[]>([]);
  readonly hiddenSignal = signal<Set<string>>(new Set());

  @Input()
  set summaries(value: EquipmentSummary[]) {
    this.summariesSignal.set(value);
  }

  @Input()
  set hidden(value: Set<string>) {
    this.hiddenSignal.set(value);
  }

  @Output()
  readonly toggle = new EventEmitter<string>();

  readonly columns = [...EQUIPMENT_COLUMNS];

  readonly filter = new FormControl('', { nonNullable: true });
  private readonly filterText = toSignal(this.filter.valueChanges, { initialValue: '' });

  readonly rows = computed(() => {
    const needle = this.filterText().trim().toLowerCase();
    const all = this.summariesSignal();
    if (needle === '') return all;
    return all.filter(({ equipmentId }) =>
      `${equipmentName(equipmentId)} ${equipmentId}`.toLowerCase().includes(needle),
    );
  });
}
