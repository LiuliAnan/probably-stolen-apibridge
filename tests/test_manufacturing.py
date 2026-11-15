import unittest
from tools.manufacturing_acceptance import ManufacturingRun


class FinishPreflightTests(unittest.TestCase):
    def test_window_cleanup_closes_reachable_front_before_occluded_back(self):
        r = ManufacturingRun.__new__(ManufacturingRun)
        pending = [{'owner_item_ids': ['front'], 'actions': ['window_close:1']},
                   {'owner_item_ids': ['back'], 'actions': []}]
        closed = []
        r.query = lambda: {'windows': {'entries': pending[:]}}
        def close(owner):
            closed.append(owner)
            self.assertEqual(owner, pending[0]['owner_item_ids'][0])
            pending.pop(0)
            if pending:
                pending[0]['actions'] = ['window_close:2']
        r.close_item_window = close
        r.clear_work_windows()
        self.assertEqual(closed, ['front', 'back'])

    def run_with(self, space=True, label='咖啡因药片'):
        r = ManufacturingRun.__new__(ManufacturingRun)
        calls = []
        r.clear_work_windows = lambda: None
        r.sample = lambda a: a
        r.stored = lambda a: {'item_id': a, 'label': label, 'count': 1}
        r.slots = lambda a: {'output': 'output'}
        r.control = lambda a, text: calls.append(('control', text)) or {'status': 'invoked'}
        def call(op, args):
            calls.append((op, args))
            if op == 'chemistry.recipes':
                return {'recipes': [{'recipe_id': 'caffeine_pill', 'name': '咖啡因药片', 'available': True}]}
            if op == 'storage.accepts':
                return {'placement_available': space}
            return {'production_performed': False}
        r.call = call
        return r, calls

    def test_full_output_does_not_invoke_production(self):
        r, calls = self.run_with(space=False)
        result = r.finish_checked('finish', 'caffeine_pill', 'pill')
        self.assertEqual(result['status'], 'blocked')
        self.assertFalse(result['production_performed'])
        self.assertNotIn(('control', '输出'), calls)

    def test_released_space_still_requires_business_verification(self):
        r, calls = self.run_with()
        result = r.finish_checked('finish', 'caffeine_pill', 'pill')
        self.assertEqual(calls.count(('control', '输出')), 1)
        self.assertFalse(result['business_completion_verified'])

    def test_wrong_exemplar_does_not_select_or_output(self):
        r, calls = self.run_with(label='其他物品')
        with self.assertRaises(ValueError):
            r.finish_checked('finish', 'caffeine_pill', 'pill')
        self.assertNotIn(('control', '输出'), calls)
        self.assertFalse(any(op == 'chemistry.select_recipe' for op, _ in calls))


if __name__ == '__main__':
    unittest.main()
