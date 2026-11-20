from copy import deepcopy
import json
from pathlib import Path
import tempfile
import unittest

from host.client import Bridge
from host.journal import TaskJournal
from host.tasks import Task
from test_recovery import DurableBridge, STEPS, receipt
from tools.effect_recovery_acceptance import probe_missing_receipt


class ReceiptLossProbeTests(unittest.TestCase):
    def test_real_file_is_absent_during_probe_and_exact_bytes_restored(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            bridge = DurableBridge()
            bridge.folder = root
            bridge.result = lambda rid: Bridge.read(root / ('res-' + rid + '.json'))
            bridge.timeout = True
            with TaskJournal(root/'journal') as journal:
                task = Task(bridge, STEPS, journal=journal)
                task.tick()
                pending = deepcopy(task.pending)
                native = receipt(pending)
                raw = json.dumps(native, indent=3).encode('utf-8')
                path = root / ('res-' + pending['request_id'] + '.json')
                path.write_bytes(raw)
                probe_missing_receipt(task, root, bridge)
                self.assertEqual(path.read_bytes(), raw)
                self.assertEqual((root/'escrow-native-receipt.json').read_bytes(), raw)
                blocked = json.loads((root/'missing-receipt-blocked.json').read_text())
                self.assertEqual(blocked['pending_request'], pending)
                self.assertEqual(len(bridge.calls), 1)
                task.reconcile()
                self.assertIsNone(task.pending)
                self.assertEqual(task.results[0]['request_id'], pending['request_id'])
                self.assertEqual(len(bridge.calls), 1)

    def test_exception_during_missing_window_still_restores_original_receipt(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            bridge = DurableBridge()
            bridge.folder = root
            bridge.timeout = True
            with TaskJournal(root/'journal') as journal:
                task = Task(bridge, STEPS, journal=journal)
                task.tick()
                pending = deepcopy(task.pending)
                raw = json.dumps(receipt(pending)).encode('utf-8')
                path = root / ('res-' + pending['request_id'] + '.json')
                path.write_bytes(raw)
                def fail(_):
                    raise RuntimeError('probe interrupted')
                bridge.result = fail
                with self.assertRaisesRegex(RuntimeError, 'probe interrupted'):
                    probe_missing_receipt(task, root, bridge)
                self.assertEqual(path.read_bytes(), raw)
                self.assertEqual(task.pending, pending)


if __name__ == '__main__':
    unittest.main()
