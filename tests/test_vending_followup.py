import copy
import unittest
from tools.vending_followup_acceptance import VendingFollowupRun


class VendingEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.before = {
            'items': [{'item_id': 'a', 'label': 'beer', 'count': 1, 'container_id': 'goods'},
                      {'item_id': 'b', 'label': 'beer', 'count': 1, 'container_id': 'goods'},
                      {'item_id': 'c', 'label': 'wire', 'count': 1, 'container_id': 'stock'}],
            'machines': {'vending_machine': {'containers': [{'role': 'inventory', 'container_id': 'goods'}]}},
            'vending': {'vending_machine': {'cash_stored': 0}},
        }
        self.after = copy.deepcopy(self.before)
        self.after['items'].pop(0)
        self.after['vending']['vending_machine']['cash_stored'] = 22

    def test_exact_sale_and_retained_duplicate(self):
        result = VendingFollowupRun.goods_transition(self.before, self.after)
        self.assertEqual(result['sold_item_ids'], ['a'])
        self.assertEqual(result['retained_item_ids'], ['b'])
        self.assertEqual(result['machine_cash_delta'], 22)

    def test_move_to_stock_cannot_be_claimed_as_sale(self):
        self.after['items'].append({**self.before['items'][0], 'container_id': 'stock'})
        with self.assertRaisesRegex(AssertionError, 'moved_not_sold'):
            VendingFollowupRun.goods_transition(self.before, self.after)

    def test_replacement_same_name_outside_machine_is_rejected(self):
        self.after['items'].append({'item_id': 'copy', 'label': 'beer', 'count': 1, 'container_id': 'stock'})
        with self.assertRaisesRegex(AssertionError, 'same_named'):
            VendingFollowupRun.goods_transition(self.before, self.after)

    def test_retained_quantity_change_is_rejected(self):
        self.after['items'][0]['count'] = 2
        with self.assertRaisesRegex(AssertionError, 'quantity_changed'):
            VendingFollowupRun.goods_transition(self.before, self.after)
