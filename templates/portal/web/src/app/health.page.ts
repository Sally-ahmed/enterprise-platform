import { ChangeDetectionStrategy, Component } from '@angular/core';
import { ServiceHealth, TranslatePipe } from '@platform/ui-kit';

@Component({
  selector: 'app-health',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ServiceHealth, TranslatePipe],
  template: `<div class="pk-page"><h1>{{ 'nav.health' | t }}</h1><pk-service-health /></div>`,
})
export class HealthPage {}
