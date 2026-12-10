import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('$app/environment', () => ({ browser: true }));
vi.mock('$app/navigation', () => ({ goto: vi.fn() }));
vi.mock('$app/paths', () => ({ resolve: (path: string) => path }));
vi.mock('$env/dynamic/public', () => ({ env: {} }));

const item = (id: string, username: string | null) => ({
	id,
	username,
	endpoint: '/api/inventory/receive',
	body: {},
	description: id,
	queuedAt: '2026-12-10T00:00:00Z',
	status: 'pending'
});

beforeEach(() => {
	localStorage.clear();
	vi.resetModules();
});

describe('offline queue', () => {
	it('shows and replays only the signed-in user’s movements', async () => {
		localStorage.setItem(
			'inventria.offlineQueue',
			JSON.stringify([item('alice-1', 'alice'), item('bob-1', 'bob'), item('legacy', null)])
		);
		localStorage.setItem('inventria_user', 'alice');
		const fetchMock = vi.fn().mockResolvedValue(new Response('{}', { status: 200 }));
		vi.stubGlobal('fetch', fetchMock);

		const queue = await import('./offlineQueue.svelte');
		expect(queue.queuedMovements().map((q) => q.id)).toEqual(['alice-1', 'legacy']);

		await queue.replayQueue();

		const keys = fetchMock.mock.calls.map(([, init]) =>
			new Headers(init.headers).get('Idempotency-Key')
		);
		expect(keys).toEqual(['alice-1', 'legacy']);
		expect(JSON.parse(localStorage.getItem('inventria.offlineQueue')!)).toHaveLength(1); // bob's stays
	});
});
