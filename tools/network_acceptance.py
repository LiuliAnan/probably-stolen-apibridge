"""S6b native contact/payment acceptance; run from menu, then rerun --reload SLOT.

Test setup is explicit and restricted to APIbridge-test saves. Unknown receipts stop.
"""
import argparse
from collections import Counter
import json
import time
import uuid
from tools.trade_acceptance import TradeRun


class NetworkRun(TradeRun):
    def menu(self):
        if self.call('network.inspect')['available']:
            return
        self.call('network.phone')
        contact = next(c for c in self.call('network.inspect')['phone']['contacts']
                       if '王尔德' in c['title'])
        self.call('network.dial', {'number': contact['number']})
        self.until(lambda: any(a.get('label') == '[浏览王尔德的服务]' for a in self.query('actions')))
        self.labelled_button('[浏览王尔德的服务]')
        self.until(lambda: self.call('network.inspect')['available'])

    def select(self, upgrade):
        return self.call('network.select', {'upgrade_id': upgrade})

    @staticmethod
    def purchase_args(row):
        return {'upgrade_id': row['selected']['upgrade_id'], 'quote_id': row['quote_id']}

    def buy(self, upgrade):
        row = self.select(upgrade)
        result = self.call('network.purchase', self.purchase_args(row))
        assert result['verified'] and result['official_unlock_event_observed']
        return result

    @staticmethod
    def inventory_signature(rows):
        return Counter(json.dumps({k: i.get(k) for k in ('label', 'count', 'shape')},
                                  ensure_ascii=False, sort_keys=True) for i in rows)

    def prepare(self):
        created = self.call('saves.new_test', {'name': 'APIbridge-test-S6b-accept-' + time.strftime('%m%d-%H%M%S')})
        self.until(lambda: len(self.query('items')) > 10)
        self.call('developer.network.prepare', {'cash': 10000, 'favor': 0})
        baseline = self.call('speed.get')
        self.call('speed.set', {'global': 4, 'dialogue': 4, 'queue': 4, 'instant_text': False})
        dossier = self.item('档案箱')
        self.action('item_open', dossier['item_id'])
        card = self.item('名片（乔·王尔德）')
        self.action('item_activate', card['item_id'])
        self.call('network.phone')
        self.call('network.dial', {'number': 8376, 'card_item_id': card['item_id']})
        self.negative('network.dial', {'number': 8376, 'card_item_id': card['item_id']})
        self.until(lambda: any(a.get('label') == '[浏览王尔德的服务]' for a in self.query('actions')))
        self.labelled_button('[浏览王尔德的服务]')
        self.until(lambda: self.call('network.inspect')['available'])
        summary = {'created': created, 'baseline_speed': baseline,
                   'permits_before': self.call('network.inspect')['permits']}
        try:
            row = self.select('GUN_PERMIT_II')
            self.negative('network.purchase', self.purchase_args(row))
            cancelled = self.purchase_args(self.select('BREWER'))
            self.call('network.close'); self.menu()
            self.negative('network.purchase', cancelled)
            self.call('developer.network.prepare', {'cash': 0, 'favor': 0})
            self.negative('network.purchase', self.purchase_args(self.select('BREWER')))
            self.call('developer.network.prepare', {'cash': 1000, 'favor': 100})
            row = self.select('BREWER')
            self.call('developer.network.prepare', {'cash': 1001, 'favor': 100})
            self.negative('network.purchase', self.purchase_args(row))
            self.call('developer.network.prepare', {'cash': 1000, 'favor': 100})
            self.call('shop.ledger.start')
            row = self.select('BREWER'); args = self.purchase_args(row); request_id = uuid.uuid4().hex
            receipt = self.bridge.call('network.purchase', args, request_id=request_id)
            self.write('mixed-payment-receipt.json', receipt)
            assert receipt['status'] == 'completed'
            assert receipt['data']['favor_spent'] == 100 and receipt['data']['cash_spent'] == 100
            assert self.bridge.call('network.purchase', args, request_id=request_id) == receipt
            self.negative('network.purchase', args)
            self.negative('network.purchase', self.purchase_args(self.select('BREWER')))
            assert self.call('shop.ledger')['cash_reconciled']
            self.call('developer.network.prepare', {'cash': 10000, 'favor': 500})
            self.call('shop.ledger.start')
            summary['favor_payments'] = [self.buy('CHEMIST'), self.buy('MINER')]
            assert all(p['cash_spent'] == 0 and p['favor_spent'] == 250 for p in summary['favor_payments'])
            summary['payments'] = []
            for upgrade in ('GUN_PERMIT_I', 'GUN_PERMIT_II', 'RETIRED_FARMER', 'BUY_REFERAL', 'EVIDENCE_REMOVAL'):
                summary['payments'].append(self.buy(upgrade))
            cooldown = self.select('EVIDENCE_REMOVAL')
            assert cooldown['selected']['cooldown_text'] and not cooldown['selected']['can_purchase']
            self.negative('network.purchase', self.purchase_args(cooldown))
            summary['ledger'] = self.call('shop.ledger'); assert summary['ledger']['cash_reconciled']
            summary['cooldown'] = cooldown['selected']
            self.call('network.close')
            summary['stored'] = self.query('stored_items')
            assert sum(i['label'] == '旧水培系统' for i in summary['stored']) == 1
            assert any(i['label'] == '名片（红魔鬼酿酒厂）' for i in summary['stored'])
            summary['checkpoint'] = self.call('developer.test.checkpoint')
            assert summary['checkpoint']['verified']
            self.write('pre-reload.json', summary)
        finally:
            summary['speed_restored'] = self.call('speed.restore')
            assert all(summary['speed_restored'][k] == baseline[k] for k in baseline
                       if k not in ('restore_available', 'actual_time_scale'))
        self.call('application.quit')
        return summary

    def reload(self, slot):
        summary = json.loads((self.output / 'pre-reload.json').read_text('utf-8'))
        assert slot == summary['created']['slot_id']
        entry = next(s for s in self.call('saves.list')['slots'] if s['slot_id'] == slot)
        assert entry['custom_name'].startswith('APIbridge-test')
        self.call('saves.load', {'slot_id': slot})
        self.until(lambda: len(self.query('stored_items')) >= len(summary['stored']))
        after = self.query('stored_items')
        assert self.inventory_signature(after) == self.inventory_signature(summary['stored'])
        self.menu()
        for upgrade in ('BREWER', 'CHEMIST', 'MINER', 'GUN_PERMIT_I', 'GUN_PERMIT_II', 'RETIRED_FARMER', 'BUY_REFERAL'):
            row = self.select(upgrade)
            assert next(u for u in row['upgrades'] if u['upgrade_id'] == upgrade)['unlocked']
            self.negative('network.purchase', self.purchase_args(row))
        cooldown = self.select('EVIDENCE_REMOVAL')
        assert next(u for u in cooldown['upgrades'] if u['upgrade_id'] == 'EVIDENCE_REMOVAL')['cooldown_remaining'] == 14
        self.call('network.close')
        summary['reload_verified'] = True
        summary['scan'] = self.call('developer.console.execute', {'command': 'mod-scan', 'arguments': ['apibridge']})
        assert 'manifest covers everything detected' in summary['scan']['value']
        self.write('summary.json', summary)
        (self.output / 'PASS.txt').write_text('S6b payments, guards, rewards and named-save reload verified; day effects recorded separately.\n', 'utf-8')
        return summary

    def day_effects(self):
        """After reload: explicit reputation fixture, native permit issue and two trading days."""
        self.call('network.close') if self.call('network.inspect')['available'] else None
        baseline = self.call('speed.get'); self.write('day-speed-baseline.json', baseline)
        self.call('speed.set', {'global': 4, 'dialogue': 4, 'queue': 4, 'instant_text': False})
        try:
            self.call('shop.ledger.start')
            self.write('permits-before-open.json', self.call('network.inspect')['permits'])
            self.call('developer.f9.execute', {'name': 'Set All Rep to Max'})
            self.call('developer.close_windows')
            self.call('shop.control', {'action': 'open'})
            self.until(lambda: self.query()['store_state'] == 1)
            self.until(lambda: self.call('network.inspect')['permits']['firearm_ii'])
            self.write('permits-after-open.json', self.call('network.inspect')['permits'])
            served = []
            for _ in range(40):
                customer = self.next_customer()
                if customer is None:
                    break
                served.append({'name': customer['customer_name'], 'intent': customer['intent']})
                self.write('day1-customers.json', served)
                self.leave(customer['customer_id'])
            else:
                raise RuntimeError('day1 queue did not drain')
            self.call('shop.control', {'action': 'close'})
            self.until(lambda: self.query()['store_state'] == 0)
            self.until(lambda: any(a['id'].startswith('bedroll:') for a in self.query('actions')))
            self.action('bedroll')
            self.until(lambda: self.call('shop.report')['closing_panel_open'])
            row = next(x for x in self.call('business.inspect')['night_services']['rows'] if x['service_id'] == 'BUY_REFERAL')
            assert not row['selected']
            self.current_action(lambda d: {'action_id': next(x for x in self.call('business.inspect')['night_services']['rows']
                                                            if x['service_id'] == 'BUY_REFERAL')['toggle_action_id']})
            self.write('service-enabled.json', self.call('business.inspect'))
            self.labelled_button('结束营业')
            self.until(lambda: self.query('run')['day_counter'] == 2, 50)
            self.until(lambda: self.call('shop.report')['night_report_open'])
            self.write('normal-night-report.json', self.call('shop.report'))
            self.labelled_button('关闭窗口（原版按钮）')
            self.write('day-ledger.json', self.call('shop.ledger'))
            assert self.call('shop.ledger')['cash_reconciled']
            self.call('shop.control', {'action': 'open'})
            self.until(lambda: self.query()['store_state'] == 1)
            seen = []; farmer = None
            for _ in range(40):
                customer = self.next_customer()
                if customer is None:
                    break
                seen.append({'name': customer['customer_name'], 'intent': customer['intent']})
                self.write('day2-customers.json', seen)
                if customer['customer_name'] == '退休农夫':
                    farmer = customer
                    assert any('种子' in (g.get('label') or '') for g in customer['goods'] if not g.get('owned'))
                    self.write('farmer-native-supply.json', customer)
                self.leave(customer['customer_id'])
            else:
                raise RuntimeError('day2 queue did not drain')
            assert farmer is not None
            self.write('day-final-state.json', self.bridge.state())
            assert self.call('shop.ledger')['cash_reconciled']
            self.call('shop.control', {'action': 'close'})
            self.until(lambda: self.query()['store_state'] == 0)
        finally:
            restored = self.call('speed.restore'); self.write('day-speed-restored.json', restored)
            assert all(restored[k] == baseline[k] for k in baseline if k not in ('restore_available', 'actual_time_scale'))
        self.call('application.quit')
        (self.output / 'DAY-PASS.txt').write_text('Native permit issue, paid closing service, overnight and next-day seed supplier verified.\n', 'utf-8')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--output', required=True)
    parser.add_argument('--reload', type=int)
    parser.add_argument('--day-effects', action='store_true')
    args = parser.parse_args()
    if args.day_effects and args.reload is None:
        parser.error('--day-effects requires --reload SLOT')
    run = NetworkRun(args.output)
    result = run.reload(args.reload) if args.reload is not None else run.prepare()
    if args.day_effects:
        run.day_effects()
    print(json.dumps({'slot': result['created']['slot_id'], 'output': str(run.output),
                      'reload_verified': result.get('reload_verified', False)}, ensure_ascii=False))


if __name__ == '__main__':
    main()
