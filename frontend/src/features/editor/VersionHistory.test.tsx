import { render, screen } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { VersionHistory } from './VersionHistory';
import type { EditorSession } from './session';

vi.mock('./api', () => ({
  listSnapshots: async () => ({
    items: [
      { id: 's1', resumeId: 'r', resumeVersion: 3, reason: 'before_agent_edit', createdAt: '2026-11-21T10:00:00Z', expiresAt: '2026-12-21T10:00:00Z' },
      { id: 's2', resumeId: 'r', resumeVersion: 2, reason: 'before_export', createdAt: '2026-11-20T10:00:00Z', expiresAt: '2026-12-20T10:00:00Z' },
      { id: 's3', resumeId: 'r', resumeVersion: 1, reason: 'auto', createdAt: '2026-11-19T10:00:00Z', expiresAt: '2026-12-19T10:00:00Z' },
    ],
    nextCursor: null,
  }),
}));

it('FV-01 labels each snapshot reason, including an AI edit', async () => {
  render(<VersionHistory session={{ resumeId: 'r', restoreSnapshot: vi.fn() } as unknown as EditorSession} onClose={() => {}} />);
  expect(await screen.findByText('Before an AI edit')).toBeVisible();
  expect(screen.getByText('Before an export')).toBeVisible();
  expect(screen.getByText('Automatic')).toBeVisible();
});
