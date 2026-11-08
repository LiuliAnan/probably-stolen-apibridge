"""Native three-location night acceptance. Disposable skip-intro saves; never replay unknown effects."""
import argparse
import json
from pathlib import Path
import time
import uuid
from tools.network_acceptance import NetworkRun


class NightRun(NetworkRun):
    def night(self):
        return self.call('afterhours.inspect')

    def close_day(self):
        state = self.query()['store_state']
        if state == 2:
            self.call('shop.control', {'action': 'open'})
            self.until(lambda: self.query()['store_state'] == 1)
        if self.query()['store_state'] == 1:
            if any('队伍里还有人在排队等候' in t['text'] for t in self.query()['texts']):
                self.confirm_early_close()
                return
            # A skip-intro first day must call at least one actual visitor before closing.
            t = self.inspect()
            if not t['can_close'] and t['can_call'] and t['customer_id'] is None:
                self.call('shop.control', {'action': 'call'})
            self.until(lambda: (lambda t: t['can_close'] and not t['readiness']['bell_locked'] and
                                not t['readiness']['interaction_blocked'])(self.inspect()), 60)
            self.call('shop.control', {'action': 'close'})
            # Native early-closing warning is a concrete, known consequence of this test.
            def closed_or_warning():
                s = self.query()
                return s if s['store_state'] == 0 or any('队伍里还有人在排队等候' in t['text'] for t in s['texts']) else None
            s = self.until(closed_or_warning)
            if s['store_state'] != 0:
                self.confirm_early_close()
            self.until(lambda: self.query()['store_state'] == 0)

    def confirm_early_close(self):
        # Scene/window animations can still change the global action version after closing.
        # Wait for two matching observations before dispatching this exact native warning.
        def stable():
            first = self.call('state.query', {'resource': 'all'})
            time.sleep(.4)
            second = self.call('state.query', {'resource': 'all'})
            return first['state_version'] == second['state_version']
        self.until(stable, 30)
        self.labelled_button('是')
        self.until(lambda: self.query()['store_state'] == 0)

    def map(self, bag='腰包'):
        self.call('afterhours.open')
        # The native door may warn about counter space before presenting bag choices.
        stage = self.until(lambda: (lambda n: n if n['bag_choices'] or n.get('departure_confirmation', {}).get('pending') else None)(self.night()))
        warning = stage.get('departure_confirmation', {})
        if warning.get('pending'):
            self.call('afterhours.confirm_departure', {'confirmation_id': warning['confirmation_id'], 'accept': True})
        choices = self.until(lambda: self.night()['bag_choices'])
        choice = next(c for c in choices if (bag in c['label'] if bag else c['label'] == '不带背包出门'))
        self.call('afterhours.choose_bag', {'choice_id': choice['item_id']})
        return self.until(lambda: (lambda n: n if n['map_open'] else None)(self.night()))

    def travel(self, location):
        n = self.call('afterhours.select', {'location_id': location})
        args = {'location_id': location, 'quote_id': n['quote_id']}
        result = self.call('afterhours.travel', args)
        assert result['verified'] and result['location_id'] == location
        return result

    def pack(self, item_id, container):
        self.until(lambda: any(i['item_id'] == item_id for i in self.query('items')))
        result = self.call('items.move', {'item_id': item_id, 'container_id': container})
        assert result['verified']
        return result

    def bag_container(self, bag='腰包'):
        bag_item = next(i for i in self.query('stored_items') if i['label'] == bag)
        self.call('storage.open', {'item_id': bag_item['item_id']})
        return self.until(lambda: next((c['container_id'] for c in self.query('stored_containers')
                                      if bag_item['item_id'] in c.get('owner_item_ids', [])), None))

    def return_home(self, accept=None):
        result = self.call('afterhours.return')
        if result.get('return_confirmation', {}).get('pending'):
            if accept is None:
                return result
            result = self.call('afterhours.confirm_return', {
                'confirmation_id': result['return_confirmation']['confirmation_id'], 'accept': accept})
        if accept is not False:
            assert result.get('verified')
            self.until(lambda: not self.night()['outside'])
            assert self.night()['visits_left_tonight'] == 0
        return result

    def sleep(self):
        day = self.query('run')['day_counter']
        self.until(lambda: any(a['id'].startswith('bedroll:') for a in self.query('actions')))
        self.action('bedroll')
        self.until(lambda: self.call('shop.report')['closing_panel_open'])
        self.labelled_button('结束营业')
        self.until(lambda: self.query('run')['day_counter'] == day + 1, 60)
        self.until(lambda: self.call('shop.report')['night_report_open'])
        self.write(f'morning-{day+1}.json', self.call('shop.report'))
        self.labelled_button('关闭窗口（原版按钮）')
        return day + 1

    def close_storage_windows(self):
        while True:
            actions = [a['id'] for a in self.query('actions') if a['id'].startswith('window_close:')]
            if not actions:
                break
            chosen = actions[0]
            self.current_action(lambda d: {'action_id': next(a['id'] for a in d['actions'] if a['id'] == chosen)})

    def arrange_bag_window(self):
        self.close_storage_windows()
        container = self.bag_container('背包（大）')
        window = next(w for w in self.query()['windows']['entries'] if w['title'] == '背包（大）')
        if abs(window['bounds']['x'] - 100) > .1 or abs(window['bounds']['y'] - 500) > .1:
            self.current_action(lambda d: {
                'action_id': next(a for w in d['windows']['entries'] if w['title'] == '背包（大）'
                                  for a in w['actions'] if a.startswith('window_move:')),
                'value': json.dumps(next({'dx': 100 - w['bounds']['x'], 'dy': 500 - w['bounds']['y']}
                                         for w in d['windows']['entries'] if w['title'] == '背包（大）'))})
        return container

    def progress(self):
        return json.loads((self.output / 'progress.json').read_text('utf-8'))

    def prepare_nights(self):
        created = self.call('saves.new_test', {'name': 'APIbridge-test-S6c-accept-' + time.strftime('%m%d-%H%M%S')})
        assert created['skip_intro'] and created['verified']
        self.until(lambda: len(self.query('items')) > 10)
        self.call('developer.network.prepare', {'cash': 10000, 'favor': 0})
        samples = self.call('developer.afterhours.samples')
        speed = self.call('speed.get')
        self.call('speed.set', {'global': 4, 'dialogue': 4, 'queue': 4, 'instant_text': False})
        fixtures = {}
        for identifier in ('backpack_large', 'flashlight', 'metal_scanner', 'nuclear_waste', 'scrap_metal'):
            rows = self.spawn(identifier)
            assert len(rows) == 1
            fixtures[identifier] = rows[0]['item_id']
        container = self.arrange_bag_window()
        for item in samples['items']:
            self.pack(item['item_id'], container)
        summary = {'created': created, 'baseline_speed': speed, 'fixtures': fixtures,
                   'samples': samples, 'phase': 'prepared',
                   'build': json.loads(Path('build/build-record.json').read_text('utf-8-sig'))}
        self.write('progress.json', summary)
        return summary

    def commissary_night(self):
        summary = self.progress(); assert summary['phase'] == 'prepared'
        n = self.night()
        if not n['outside']:
            self.close_day(); self.map('背包（大）')
            before = self.night()['visits_left_tonight']
            cancelled = self.call('afterhours.select', {'location_id': 'commissary'})
            self.call('afterhours.close_map')
            assert self.night()['visits_left_tonight'] == before
            self.map('背包（大）')
            self.negative('afterhours.travel', {'location_id': 'commissary', 'quote_id': cancelled['quote_id']})
            self.travel('commissary'); self.call('afterhours.commissary.open')
        else:
            # Resume only before any payment; never replay a partly executed purchase phase.
            assert n['location_id'] == 'commissary' and n['commissary']['balance'] == 0
            assert not list(self.output.glob('purchase-*.json'))
        self.until(lambda: any(a.get('label') == '兑换有效食品券' for a in self.query('actions')))
        redeemed = self.call('afterhours.commissary.redeem', {'expected_balance': self.night()['commissary']['balance']})
        assert redeemed['redeemed_amount'] == 160 and redeemed['cash_unchanged']
        assert self.call('afterhours.commissary.redeem', {'expected_balance': 160})['redeemed_amount'] == 0
        products = self.night()['commissary']['products']; assert len(products) == 7
        purchases = []
        for product in products + [next(p for p in products if p['product_id'] == 'bandage_item')] * 3:
            p = self.call('afterhours.commissary.select', {'product_id': product['product_id']})
            args = {'product_id': product['product_id'], 'quote_id': p['quote_id']}
            rid = uuid.uuid4().hex
            receipt = self.bridge.call('afterhours.commissary.buy', args, request_id=rid)
            self.write('purchase-' + rid + '.json', receipt); assert receipt['status'] == 'completed', receipt
            assert self.bridge.call('afterhours.commissary.buy', args, request_id=rid) == receipt
            self.negative('afterhours.commissary.buy', args)
            purchases.append(receipt['data'])
        assert self.night()['commissary']['balance'] == 6
        for product in ('bandage_item', 'nutrifruit'):
            p = self.call('afterhours.commissary.select', {'product_id': product})
            self.negative('afterhours.commissary.buy', {'product_id': product, 'quote_id': p['quote_id']})
        self.call('afterhours.commissary.close')
        self.return_home(False)
        bag = self.bag_container('背包（大）')
        discarded = purchases[-1]['delivered_items'][0]['item_id']
        carried = []
        for p in purchases:
            item = p['delivered_items'][0]['item_id']
            if item != discarded:
                self.pack(item, bag); carried.append(item)
        self.return_home(True)
        stored = {i['item_id'] for i in self.query('stored_items')}
        assert all(i in stored for i in carried) and discarded not in stored
        self.negative('afterhours.open', {})
        summary.update(phase='commissary_done', commissary={'redeem': redeemed, 'purchases': purchases,
                       'carried': carried, 'discarded': discarded, 'balance': 6})
        self.write('progress.json', summary)
        return summary

    def jackson_night(self):
        summary = self.progress(); assert summary['phase'] == 'commissary_done'
        if self.query('run')['day_counter'] == 1:
            self.sleep()
            bag = self.arrange_bag_window()
            self.pack(summary['fixtures']['scrap_metal'], bag)
        else:
            assert self.query('run')['day_counter'] == 2 and not self.night()['outside']
            bag = self.arrange_bag_window()
            material = next(i for i in self.query('stored_items') if i['item_id'] == summary['fixtures']['scrap_metal'])
            if material['container_id'] != bag:
                assert self.query()['store_state'] == 2
                self.pack(material['item_id'], bag)
        self.close_day(); self.map('背包（大）')
        owned_before = {i['item_id'] for i in self.query('stored_items')}
        self.travel('dr_jackson')
        self.until(lambda: self.inspect()['readiness']['counter_goods_complete'])
        self.call('shop.ledger.start')
        stock = self.inspect()['goods']; assert stock and all(not g['owned'] for g in stock)
        large = next(g for g in stock if g['label'] in ('冰箱', '熔炉', '机器区', '储藏区'))
        self.stage(large['item_id'])
        t = self.inspect(); self.call('shop.control', {'action': 'greet', 'customer_id': t['customer_id']})
        self.until(lambda: self.inspect()['primary']['available'])
        g = self.quote(large['item_id']); t = self.inspect()
        bought = self.call('trade.buy', {'item_id': g['item_id'], 'customer_id': t['customer_id'], 'expected_price': g['offer']})
        assert bought['verified']
        self.call('shop.control', {'action': 'close_trade'})
        bag = self.bag_container('背包（大）')
        material = summary['fixtures']['scrap_metal']
        self.pack(material, self.inspect()['containers']['back'])
        t = self.inspect(); self.call('shop.control', {'action': 'greet', 'customer_id': t['customer_id']})
        g = self.quote(material); t = self.inspect()
        assert g['offer'] is not None and not g['refusal']
        sold = self.call('trade.sell', {'item_id': material, 'customer_id': t['customer_id'], 'expected_price': g['offer']})
        assert sold['verified']
        ledger = self.call('shop.ledger'); assert ledger['cash_reconciled']
        self.call('shop.control', {'action': 'close_trade'})
        # Purchased large equipment stays on the native floor; Jackson transports it.
        self.return_home(True)
        owned = {i['item_id'] for i in self.query('stored_items')}
        assert large['item_id'] in owned and material not in owned
        assert all(g['item_id'] not in owned for g in stock if g['item_id'] != large['item_id'])
        assert owned - owned_before == {large['item_id']}
        self.negative('afterhours.open', {})
        summary.update(phase='jackson_done', jackson={'bought': bought, 'sold': sold, 'ledger': ledger,
                       'unbought_count': len(stock) - 1})
        self.write('progress.json', summary)
        return summary

    def dumping_night(self):
        summary = self.progress(); assert summary['phase'] == 'jackson_done'
        self.sleep()
        bag = self.arrange_bag_window()
        stock = self.inspect()['containers']['stock']
        # Empty bought food to the real store before carrying test tools and waste.
        for i in self.query('stored_items'):
            if i['container_id'] == bag:
                self.pack(i['item_id'], stock)
        for identifier in ('flashlight', 'metal_scanner', 'nuclear_waste'):
            self.pack(summary['fixtures'][identifier], bag)
        self.close_day(); self.map('背包（大）'); self.travel('dumping_ground')
        arrival = self.night(); self.write('dump-arrival.json', arrival)
        assert arrival['scavenging']['attempts_left'] == 5
        self.negative('afterhours.scavenge', {'expected_attempts': 4})
        searches = []
        while self.night()['scavenging']['can_search']:
            args = {'expected_attempts': self.night()['scavenging']['attempts_left']}; rid = uuid.uuid4().hex
            receipt = self.bridge.call('afterhours.scavenge', args, request_id=rid)
            self.write('search-' + rid + '.json', receipt); assert receipt['status'] == 'completed', receipt
            assert self.bridge.call('afterhours.scavenge', args, request_id=rid) == receipt
            searches.append(receipt['data'])
        exhausted = self.night(); self.write('dump-exhausted.json', exhausted)
        self.negative('afterhours.scavenge', {'expected_attempts': exhausted['scavenging']['attempts_left']})
        bag = self.bag_container('背包（大）'); waste = summary['fixtures']['nuclear_waste']
        self.pack(waste, exhausted['ground']['container_id'])
        carried = []
        for i in exhausted['ground']['items']:
            accepts = self.call('storage.accepts', {'item_id': i['item_id'], 'container_id': bag})
            if accepts['placement_available']:
                self.pack(i['item_id'], bag); carried.append(i['item_id'])
        left = self.night()['ground']['items']; assert any(i['item_id'] == waste for i in left)
        self.return_home(False)
        assert any(i['item_id'] == waste for i in self.night()['ground']['items'])
        self.return_home(True)
        owned = {i['item_id'] for i in self.query('stored_items')}
        assert waste not in owned and all(i in owned for i in carried)
        assert all(summary['fixtures'][k] in owned for k in ('flashlight', 'metal_scanner', 'backpack_large'))
        self.negative('afterhours.open', {})
        summary.update(phase='dump_done', dump={'searches': searches, 'carried': carried,
                       'abandoned': left, 'waste_returned': False, 'searches_remaining': exhausted['scavenging']['attempts_left']})
        self.write('progress.json', summary)
        return summary

    def finish_nights(self):
        summary = self.progress(); assert summary['phase'] == 'dump_done'
        summary['task'] = self.flow([{'operation': 'afterhours.inspect', 'verify': [
            {'path': 'result.outside', 'eq': False},
            {'path': 'result.visits_left_tonight', 'eq': 0}]}], '核对三地点完成后的夜间状态')
        self.call('bridge.stop'); self.negative('afterhours.inspect', {}); self.call('bridge.resume')
        self.call('developer.f9.execute', {'name': 'Toggle Dev Mode'})
        try:
            assert not self.call('state.query')['available']
            for operation in ('inspect', 'open', 'choose_bag', 'confirm_departure', 'select', 'travel',
                              'return', 'confirm_return', 'commissary.open', 'commissary.close',
                              'commissary.select', 'commissary.buy', 'commissary.redeem', 'scavenge'):
                self.negative('afterhours.' + operation, {})
            self.negative('developer.afterhours.samples', {})
        finally:
            self.call('developer.f9.execute', {'name': 'Toggle Dev Mode'})
            self.call('developer.close_windows')
        summary['isolation_verified'] = True
        summary['scan'] = self.call('developer.console.execute', {'command': 'mod-scan', 'arguments': ['apibridge']})
        assert 'manifest covers everything detected' in summary['scan']['value']
        # Complete the third normal night: the original morning save persists all three outings.
        assert self.sleep() == 4
        summary['stored'] = self.query('stored_items')
        summary['cash'] = self.inspect()['cash']
        summary['night_saved'] = self.night()
        summary['speed_restored'] = self.call('speed.restore')
        baseline = summary['baseline_speed']
        assert all(summary['speed_restored'][k] == baseline[k] for k in baseline
                   if k not in ('restore_available', 'actual_time_scale'))
        assert summary['speed_restored']['actual_time_scale'] == 1
        summary['phase'] = 'saved_night3'
        self.write('progress.json', summary)
        self.call('application.quit')
        return summary

    def prepare_reload(self):
        summary = self.progress(); assert summary['phase'] == 'saved_night3'
        source = summary['created']['slot_id']
        entry = next(s for s in self.call('saves.list')['slots'] if s['slot_id'] == source)
        assert entry['day'] == 4 and entry['cash'] == summary['cash']
        copied = self.call('saves.duplicate', {'slot_id': source,
            'name': 'APIbridge-test-S6c-reload-' + time.strftime('%m%d-%H%M%S')})
        assert copied['verified'] and copied['source_slot'] == source
        self.call('saves.load', {'slot_id': copied['slot_id']})
        self.until(lambda: len(self.query('stored_items')) >= len(summary['stored']))
        assert self.inventory_signature(self.query('stored_items')) == self.inventory_signature(summary['stored'])
        assert self.night()['commissary']['balance'] == summary['night_saved']['commissary']['balance']
        assert self.night()['visits_left_tonight'] == summary['night_saved']['visits_left_tonight']
        assert self.inspect()['cash'] == summary['cash']
        summary['reload_copy'] = copied
        summary['checkpoint'] = self.call('developer.test.checkpoint'); assert summary['checkpoint']['verified']
        summary['phase'] = 'checkpointed'
        self.write('progress.json', summary)
        self.call('application.quit')
        return summary

    def verify_reload(self):
        summary = self.progress(); assert summary['phase'] == 'checkpointed'
        slot = summary['reload_copy']['slot_id']
        entry = next(s for s in self.call('saves.list')['slots'] if s['slot_id'] == slot)
        assert entry['custom_name'].startswith('APIbridge-test')
        self.call('saves.load', {'slot_id': slot})
        self.until(lambda: len(self.query('stored_items')) >= len(summary['stored']))
        assert self.inventory_signature(self.query('stored_items')) == self.inventory_signature(summary['stored'])
        assert self.night()['commissary']['balance'] == summary['night_saved']['commissary']['balance']
        assert self.night()['visits_left_tonight'] == summary['night_saved']['visits_left_tonight']
        assert self.inspect()['cash'] == summary['cash']
        assert not self.night()['outside']
        summary['phase'] = 'verified'
        summary['reload_verified'] = True
        self.write('summary.json', summary); self.write('progress.json', summary)
        (self.output / 'PASS.txt').write_text('S6c three native locations, payments, material sale, random search, carry/discard/waste, guards, task, isolation and reload verified.\n', 'utf-8')
        self.call('application.quit')
        return summary


def main():
    p = argparse.ArgumentParser()
    p.add_argument('--output', required=True)
    p.add_argument('--new', action='store_true')
    p.add_argument('--phase', choices=('prepare', 'commissary', 'jackson', 'dump', 'finish', 'reload-prepare', 'reload-verify'))
    args = p.parse_args()
    r = NightRun(args.output)
    if args.new:
        r.prepare_nights(); r.commissary_night(); r.jackson_night(); r.dumping_night(); r.finish_nights()
    elif args.phase:
        {'prepare': r.prepare_nights, 'commissary': r.commissary_night,
         'jackson': r.jackson_night, 'dump': r.dumping_night, 'finish': r.finish_nights,
         'reload-prepare': r.prepare_reload, 'reload-verify': r.verify_reload}[args.phase]()
    summary = r.progress()
    print(json.dumps({'phase': summary['phase'], 'test_slot': summary['created']['slot_id'],
                      'reload_slot': summary.get('reload_copy', {}).get('slot_id'),
                      'evidence': str(r.output)}, ensure_ascii=False))


if __name__ == '__main__':
    main()
