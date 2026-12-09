import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', loadComponent: () => import('./features/dashboard.component').then(m => m.DashboardComponent), title: 'Overview · FinTrack' },
  { path: 'invoices', loadComponent: () => import('./features/invoices.component').then(m => m.InvoicesComponent), title: 'Invoices · FinTrack' },
  { path: 'payments', loadComponent: () => import('./features/payments.component').then(m => m.PaymentsComponent), title: 'Payments · FinTrack' },
  { path: 'audit', loadComponent: () => import('./features/audit.component').then(m => m.AuditComponent), title: 'Activity · FinTrack' },
  { path: '**', redirectTo: '' },
];
