import copy
import unittest

from tools.hopper_followup_acceptance import HopperFollowupRun


class TransferEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.run = HopperFollowupRun.__new__(HopperFollowupRun)
        self.run.sample = lambda alias: alias
        self.before = {'items': [
            {'item_id': 'a', 'label': '药片', 'count': 1, 'container_id': 'machine'},
            {'item_id': 'b', 'label': '药片', 'count': 1, 'container_id': 'relay'},
            {'item_id': 'c', 'label': '其他药片', 'count': 1, 'container_id': 'elsewhere'},
        ]}
        self.after = copy.deepcopy(self.before)
        for row in self.after['items'][:2]:
            row['container_id'] = 'sink'

    def test_two_sources_share_destination_without_changing_instances(self):
        self.assertEqual(len(self.run.check_transfer(self.before, self.after, ['a', 'b'], 'sink')), 2)

    def test_new_same_named_instance_is_not_mistaken_for_conservation(self):
        self.after['items'].append({'item_id': 'extra', 'label': '药片', 'count': 1, 'container_id': 'sink'})
        with self.assertRaises(AssertionError):
            self.run.check_transfer(self.before, self.after, ['a', 'b'], 'sink')

    def test_quantity_loss_and_wrong_destination_fail_verification(self):
        self.after['items'][0]['count'] = 0
        with self.assertRaises(AssertionError):
            self.run.check_transfer(self.before, self.after, ['a', 'b'], 'sink')
        self.after['items'][0]['count'] = 1
        self.after['items'][1]['container_id'] = 'relay'
        with self.assertRaises(AssertionError):
            self.run.check_transfer(self.before, self.after, ['a', 'b'], 'sink')
