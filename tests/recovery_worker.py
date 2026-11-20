"""Crash-test subprocess. Operates only on the temporary directory supplied by tests."""
import json
from pathlib import Path
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from host.client import Bridge
from host.journal import TaskJournal
from host.tasks import Task


def main():
    folder, stage = Path(sys.argv[1]), sys.argv[2]

    def stop_at_boundary():
        (folder / 'boundary.json').write_text(json.dumps({'stage': stage}), encoding='utf-8')
        while True:
            time.sleep(.1)

    class Transport(Bridge):
        def call(self, operation, args=None, **kwargs):
            if operation == 'state.query':
                return {'status': 'completed', 'data': {'data': self.state()['state'], 'state_version': 1}}
            if stage == 'before_publish':
                stop_at_boundary()
            return super().call(operation, args, timeout=30, **kwargs)

        def result(self, request_id):
            result = super().result(request_id)
            if result is not None and stage == 'after_effect':
                stop_at_boundary()
            return result

    bridge = Transport(folder)
    with TaskJournal(folder / 'journal') as journal:
        task = Task(bridge, [{'operation': 'items.move', 'args': {'item_id': 'exact-test-instance'},
                    'verify': [{'path': 'result.verified', 'eq': True}]},
                    {'kind': 'wait', 'until': [{'path': 'state.cash', 'eq': -1}]}], journal=journal)
        checkpoint = task._checkpoint

        def record_boundary():
            checkpoint()
            if stage == 'after_receipt' and task.phase == 'verify' and task.pending is None:
                stop_at_boundary()

        task._checkpoint = record_boundary
        task.tick()
        if stage == 'after_step':
            task.tick()
            stop_at_boundary()
        while True:
            time.sleep(.1)


if __name__ == '__main__':
    main()
