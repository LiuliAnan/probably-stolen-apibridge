"""S3b real native tools and item operations. Never replay a mutation after a timeout.

Use a fresh output directory. Check receipts before resuming a partially completed phase.
"""
import argparse
import json
import time
import uuid
from host.tasks import Task
from tools.trade_acceptance import TradeRun


class ToolRun(TradeRun):
    def progress(self):
        return json.loads((self.output / 'progress.json').read_text('utf-8'))

    def save(self, s, phase):
        s['phase'] = phase
        self.write('progress.json', s)
        print(phase, flush=True)

    def raw(self, op, args, request_id=None):
        rid = request_id or uuid.uuid4().hex
        result = self.bridge.call(op, args, request_id=rid)
        self.write(f'{time.time_ns()}-{op}.json', result)
        assert result['status'] not in ('rejected', 'outcome_unknown'), result
        assert self.bridge.call(op, args, request_id=rid) == result
        self.write(f'{rid}-same-id.json', self.bridge.result(rid))
        return result['data']

    def use_ids(self, source, target, once=False):
        args = {'item_id': source, 'target_item_id': target}
        return self.raw('items.use', args) if once else self.call('items.use', args)

    def spawn_one(self, identifier):
        before = {i['item_id'] for i in self.query('stored_items')}
        self.spawn(identifier)
        rows = [i for i in self.query('stored_items') if i['item_id'] not in before]
        if not rows:
            rows = self.until(lambda: [i for i in self.query('stored_items') if i['item_id'] not in before])
        assert len(rows) == 1, rows
        return rows[0]['item_id']

    def prepare(self):
        if (self.output / 'progress.json').exists():
            s = self.progress(); assert s['phase'] == 'preparing'
        else:
            created = self.call('saves.new_test', {'name': 'APIbridge-test-S3b-' + time.strftime('%m%d-%H%M%S')})
            assert created['verified'] and created['skip_intro']
            s = {'created': created, 'baseline_speed': self.call('speed.get'), 'samples': {}}
            assert s['baseline_speed']['actual_time_scale'] == 1
            self.save(s, 'preparing')
        if 'crate' not in s['samples']:
            s['samples']['crate'] = self.call('developer.tools.prepare', {'scenario': 'crate_sample'})['item_id']
            self.write('progress.json', s)
        self.until(lambda: any(i['item_id'] == s['samples']['crate'] for i in self.query('items')))
        assert not any(s['samples']['crate'] in c.get('owner_item_ids', []) for c in self.query('stored_containers'))
        specs = {'water': 'water_jug', 'other_water': 'water_jug', 'strip': 'water_test_strip',
            'empty_strip': 'water_test_strip', 'aquascan': 'aquascan', 'chem': 'chem_scanner',
            'dropper': '5ml_dropper', 'cylinder': '25ml_cylinder', 'labeler': 'labeler',
            'blue': 'labeler_blue', 'gene': 'gene_scanner', 'seed': 'nutrifruit_seed',
            'xray': 'xray_scanner', 'key': 'cmd_keycard', 'cage': 'animal_cage', 'toolbox': 'toolbox',
            'repair_scrap': 'scrap_metal', 'toolbox_scrap': 'scrap_metal', 'ingot': 'metal_ingot',
            'corrupt': 'system_module_corrupt', 'electronic': 'common_electronic', 'extractor': 'module_extractor',
            'module': 'system_module_performance', 'kit': 'module_bay_expansion_kit',
            'machine': 'water_purifier', 'pack': 'common_chemical', 'battery': 'energy_credit', 'aug': 'aug_scanner'}
        for alias, identifier in specs.items():
            if alias in s['samples']: continue
            s['samples'][alias] = self.spawn_one(identifier)
            self.write('progress.json', s)
            print('sample', alias, flush=True)
        self.call('developer.water.prepare', {'item_id': s['samples']['water']})
        self.save(s, 'prepared')

    def diagnostics(self):
        s = self.progress(); assert s['phase'] == 'prepared'; a = s['samples']; water = a['water']
        s['catalog'] = self.call('tools.catalog')
        for tool in ('strip', 'chem', 'xray'):
            assert not self.call('tools.read', {'tool_item_id': a[tool], 'item_id': water})['available']
            self.negative('items.use', {'item_id': a[tool], 'target_item_id': a['toolbox']})
        self.negative('items.use', {'item_id': a['empty_strip'], 'target_item_id': a['other_water']})
        result = self.use_ids(a['strip'], water, once=True)
        s['strip'] = result['diagnostic']
        assert s['strip']['available'] and s['strip']['purity_display'] == '90.00%'
        assert s['strip']['item_id'] == water
        assert not self.call('tools.read', {'tool_item_id': a['strip'], 'item_id': a['other_water']})['available']
        self.call('tools.close', {'kind': 'water_strip'})
        assert not self.call('tools.read', {'tool_item_id': a['strip'], 'item_id': water})['available']
        history = self.call('knowledge.read', {'item_id': water})
        assert history['records'][0]['historical'] and history['records'][0]['validity'] == 'no_observed_change'
        self.negative('items.use', {'item_id': a['strip'], 'target_item_id': water})
        s['chemical'] = self.use_ids(a['chem'], water)['diagnostic']
        assert s['chemical']['available'] and '90.00%' in s['chemical']['components_text']
        matched = self.call('tools.match_label', {'tool_item_id': a['chem'], 'item_id': water})
        assert matched['measurement']['labelled'].endswith('铁锈水')
        self.negative('tools.match_label', {'tool_item_id': a['chem'], 'item_id': water})
        self.call('tools.close', {'kind': 'chemical'})
        s['aquascan'] = self.use_ids(a['aquascan'], water)['measurement']
        assert s['aquascan']['available'] and len(s['aquascan']['components']) == 7
        self.call('water.close')
        assert not self.call('tools.genetics', {'tool_item_id': a['gene'], 'item_id': a['seed']})['available']
        self.call('items.toggle', {'item_id': a['gene']})
        s['genetics'] = self.call('tools.genetics', {'tool_item_id': a['gene'], 'item_id': a['seed']})
        assert s['genetics']['available'] and s['genetics']['terms_text']
        self.negative('tools.genetics', {'tool_item_id': a['gene'], 'item_id': water})
        self.call('items.toggle', {'item_id': a['gene']})
        assert not self.call('tools.genetics', {'tool_item_id': a['gene'], 'item_id': a['seed']})['available']
        s['xray'] = self.use_ids(a['xray'], a['crate'])['diagnostic']
        assert s['xray']['available'] and s['xray']['silhouettes']
        assert all(x['label'] == 'Scanned Item' and 'identifier' not in x for x in s['xray']['silhouettes'])
        self.call('tools.close', {'kind': 'xray'})
        assert not self.call('storage.open', {'item_id': a['crate']})['open']
        self.use_ids(a['key'], a['crate'], once=True)
        self.call('storage.open', {'item_id': a['crate']})
        self.close_item_window(a['crate'])
        assert any(a['crate'] in c.get('owner_item_ids', []) for c in self.query('stored_containers'))
        self.save(s, 'diagnostics_done')

    def operations(self):
        s = self.progress(); assert s['phase'] == 'diagnostics_done'; a = s['samples']; water = a['water']
        transfers = []
        for src, target, amount in [(a['dropper'], water, 5), (a['dropper'], a['other_water'], 5),
                                   (water, a['cylinder'], 25), (a['cylinder'], a['other_water'], 25)]:
            result = self.raw('liquid.transfer', {'item_id': src, 'target_item_id': target, 'amount_ml': amount})
            assert result['verified'] and result['transferred_ml'] == amount
            transfers.append(result)
        s['transfers'] = transfers
        self.negative('liquid.transfer', {'item_id': water, 'target_item_id': a['cylinder'], 'amount_ml': 3})
        hist = self.call('knowledge.read', {'item_id': water})
        assert all(r['validity'] == 'invalidated' for r in hist['records'])
        self.use_ids(a['aquascan'], water); self.call('water.close')
        self.use_ids(a['labeler'], water)
        labels = self.call('labels.inspect', {'item_id': water}); row = labels['rows'][0]
        assert '铁锈水' in row['options'][row['selected']]
        self.call('labels.set', {'item_id': water, 'quote_id': labels['quote_id'], 'category': row['category'], 'index': row['selected']})
        self.negative('labels.set', {'item_id': water, 'quote_id': labels['quote_id'], 'category': row['category'], 'index': row['selected']})
        self.call('labels.close')
        self.use_ids(a['blue'], a['other_water']); label = self.call('labels.inspect', {'item_id': a['other_water']})
        self.call('labels.set', {'item_id': a['other_water'], 'quote_id': label['quote_id'], 'text': 'S3b 30mL 实测样本'})
        assert 'S3b 30mL 实测样本' in self.call('items.detail', {'item_id': a['other_water']})['text']
        self.call('developer.tools.prepare', {'scenario': 'damaged_cage', 'item_id': a['cage']})
        s['repair'] = self.use_ids(a['repair_scrap'], a['cage'], once=True)['inventory_delta']
        assert '(90/100)' in s['repair']['changed'][0]['after']['text']
        cage_before = next(c['capacity'] for c in self.query('stored_containers') if a['cage'] in c.get('owner_item_ids', []) and c['kind'] == 'grid')
        s['cage_expansion'] = self.use_ids(a['ingot'], a['cage'], once=True)['inventory_delta']
        assert s['cage_expansion']['removed'] and s['cage_expansion']['changed']
        cage_after = next(c['capacity'] for c in self.query('stored_containers') if a['cage'] in c.get('owner_item_ids', []) and c['kind'] == 'grid')
        assert cage_after['height'] == cage_before['height'] + 1
        s['cage_capacity'] = {'before': cage_before, 'after': cage_after}
        s['toolbox_expansion'] = self.use_ids(a['toolbox_scrap'], a['toolbox'], once=True)['inventory_delta']
        assert '4/9' in s['toolbox_expansion']['changed'][0]['after']['text'].replace(' ', '')
        s['module_repair'] = self.use_ids(a['electronic'], a['corrupt'], once=True)['inventory_delta']
        assert len(s['module_repair']['created']) == 1 and len(s['module_repair']['removed']) == 2
        for n in range(6):
            self.call('developer.tools.prepare', {'scenario': 'stuck_module', 'item_id': a['module']})
            self.use_ids(a['extractor'], a['module'], once=True)
        self.call('developer.tools.prepare', {'scenario': 'stuck_module', 'item_id': a['module']})
        self.negative('items.use', {'item_id': a['extractor'], 'target_item_id': a['module']})
        # Advanced extractor has no consumable; ordinary extraction remains native.
        adv = self.spawn_one('module_extractor_advanced'); self.use_ids(adv, a['module'])
        self.call('storage.open', {'item_id': a['machine']})
        self.separate_machine_window(a['machine'])
        slots = {i['role']: i['container_id'] for i in self.call('machines.inspect', {'item_id': a['machine']})['containers']}
        stock = self.inspect()['containers']['stock']
        self.move(a['module'], slots['modules']); self.move(a['module'], stock)
        self.call('storage.open', {'item_id': a['machine'], 'open': False})
        module_before = next(c['capacity'] for c in self.query('stored_containers') if c['container_id'] == slots['modules'])
        s['module_bay_expansion'] = self.use_ids(a['kit'], a['machine'], once=True)['inventory_delta']
        assert s['module_bay_expansion']['removed']
        module_after = next(c['capacity'] for c in self.query('stored_containers') if c['container_id'] == slots['modules'])
        assert sum(row.count(0) for row in module_after['native_mask']) > sum(row.count(0) for row in module_before['native_mask'])
        s['module_capacity'] = {'before': module_before, 'after': module_after}
        self.call('items.activate', {'item_id': a['pack']})
        c = self.until(lambda: (lambda x: x if x['available'] else None)(self.call('items.confirmation')))
        cancelled = self.call('items.confirm', {'confirmation_id': c['confirmation_id'], 'accept': False})
        assert not cancelled['delta']['observed_change']
        self.negative('items.confirm', {'confirmation_id': c['confirmation_id'], 'accept': True})
        self.call('items.activate', {'item_id': a['pack']})
        c = self.until(lambda: (lambda x: x if x['available'] else None)(self.call('items.confirmation')))
        s['unpack'] = self.raw('items.confirm', {'confirmation_id': c['confirmation_id'], 'accept': True})
        assert len(s['unpack']['delta']['created']) == 5 and len(s['unpack']['delta']['removed']) == 1
        self.save(s, 'operations_done')

    def purchasing(self):
        s = self.progress(); assert s['phase'] == 'operations_done'; a = s['samples']
        self.call('speed.set', {'global': 1, 'dialogue': 8, 'arrive': 1, 'leave': 1, 'instant_text': True})
        self.call('developer.network.prepare', {'cash': 10000})
        self.call('developer.trade.enqueue', {'kind': 'stamp_seller'})
        self.call('shop.control', {'action': 'open'})
        t = self.next_customer()
        assert t is not None
        self.flow([{'kind': 'trade.close'}])
        offer = self.call('developer.tools.prepare', {'scenario': 'water_offer'})['item_id']
        s['offer'] = offer
        s['before_buy'] = self.use_ids(a['chem'], offer)['diagnostic']
        assert s['before_buy']['available'] and not s['before_buy']['can_match_label']
        self.call('tools.close', {'kind': 'chemical'})
        strip = self.spawn_one('water_test_strip')
        assert self.use_ids(strip, offer)['diagnostic']['available']
        self.call('tools.close', {'kind': 'water_strip'})
        # The aug scanner reports a current customer through its ordinary tooltip only.
        customer = self.inspect()['customer_id']
        self.negative('items.activate', {'item_id': a['aug'], 'customer_id': customer})
        self.call('storage.open', {'item_id': a['aug']})
        self.separate_machine_window(a['aug'])
        containers = self.query('stored_containers')
        slot = next(c['container_id'] for c in containers if a['aug'] in c.get('owner_item_ids', []))
        self.move(a['battery'], slot)
        s['battery_before'] = self.call('items.detail', {'item_id': a['battery']})['text']
        self.call('storage.open', {'item_id': a['aug'], 'open': False})
        self.negative('items.activate', {'item_id': a['aug'], 'customer_id': 'customer:obsolete'})
        s['aug_scan'] = self.raw('items.activate', {'item_id': a['aug'], 'customer_id': customer})
        assert s['aug_scan']['delta']['observed_change']
        self.negative('items.activate', {'item_id': a['aug'], 'customer_id': customer})
        self.call('storage.open', {'item_id': a['aug']})
        s['battery_after'] = self.call('items.detail', {'item_id': a['battery']})['text']
        assert '(100/100kJ)' in s['battery_before'].replace(' ', '') and '(75/100kJ)' in s['battery_after'].replace(' ', '')
        self.close_item_window(a['aug'])
        # Buy the exact inspected instance; original trading callback remains authoritative.
        s['buy'] = self.buy_one(offer)
        assert s['buy']['verified']
        self.flow([{'kind': 'trade.close'}])
        # The test stock is deliberately crowded. Store the earlier measured jug in
        # the purifier's native water slot before bringing the acquired jug inside.
        self.call('storage.open', {'item_id': a['machine']})
        self.separate_machine_window(a['machine'])
        water_slot = next(c['container_id'] for c in self.call('machines.inspect', {'item_id': a['machine']})['containers'] if c['role'] == 'water_container')
        self.move(a['water'], water_slot)
        self.close_item_window(a['machine'])
        self.move(offer, self.inspect()['containers']['stock'])
        hist = self.call('knowledge.read', {'item_id': offer})
        assert any(h['kind'] == 'chemical' and h['validity'] == 'no_observed_change' for h in hist['records'])
        self.save(s, 'purchasing_done')

    def finish(self):
        s = self.progress(); assert s['phase'] == 'purchasing_done'; a = s['samples']
        # Native SaveGame persists main/back storage, but does not serialize the
        # customer-side front counter. Secure every owned item before checkpoint.
        trade = self.inspect()
        for item in [g for g in trade['goods'] if g['side'] == 'front' and g['owned']]:
            destination = next((trade['containers'][side] for side in ('stock', 'back')
                if self.call('storage.accepts', {'item_id': item['item_id'], 'container_id': trade['containers'][side]})['placement_available']), None)
            assert destination, 'No persistent storage space; stop before checkpoint'
            self.move(item['item_id'], destination)
        s['task'] = self.flow([{'operation': 'tools.genetics', 'args': {'tool_item_id': a['gene'], 'item_id': a['seed']},
            'verify': [{'path': 'result.available', 'eq': False}]}], 'S3b 普通任务读取实际工具状态')
        self.call('bridge.stop'); self.negative('items.toggle', {'item_id': a['gene']}); self.call('bridge.resume')
        self.call('developer.f9.execute', {'name': 'Toggle Dev Mode'})
        try:
            assert not self.call('state.query')['available']
            for op in ('tools.catalog', 'tools.read', 'tools.genetics', 'tools.close', 'tools.match_label',
                       'items.activate', 'items.toggle', 'items.confirmation', 'items.confirm',
                       'labels.inspect', 'labels.set', 'labels.close', 'liquid.transfer', 'developer.tools.prepare'):
                self.negative(op, {})
        finally:
            self.call('developer.f9.execute', {'name': 'Toggle Dev Mode'}); self.call('developer.close_windows')
        s['scan'] = self.call('developer.console.execute', {'command': 'mod-scan', 'arguments': ['apibridge']})
        assert 'detected: none' in s['scan']['value']
        s['speed_restored'] = self.call('speed.restore')
        assert s['speed_restored']['actual_time_scale'] == 1
        s['stored'] = self.query('stored_items')
        s['checkpoint'] = self.call('developer.test.checkpoint'); assert s['checkpoint']['verified']
        self.save(s, 'checkpointed')
        self.call('application.quit')

    @staticmethod
    def signature(rows):
        return sorted(json.dumps({k: i[k] for k in ('label', 'count', 'shape')}, ensure_ascii=False, sort_keys=True) for i in rows)

    def reload(self):
        s = self.progress(); assert s['phase'] == 'checkpointed'
        self.call('saves.load', {'slot_id': s['created']['slot_id']})
        current = self.query('stored_items')
        assert self.signature(current) == self.signature(s['stored'])
        water = next(i['item_id'] for i in current if 'S3b 30mL 实测样本' in i['label'])
        assert not self.call('knowledge.read', {'item_id': water})['available']
        s['reload_inventory_match'] = True
        self.save(s, 'verified')
        self.write('summary.json', s)
        (self.output / 'PASS.txt').write_text('S3b native diagnostics and item operations passed; see summary and scope.\n', 'utf-8')
        self.call('application.quit')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--output', required=True)
    parser.add_argument('--phase', choices=['all', 'prepare', 'diagnostics', 'operations', 'purchasing', 'finish', 'reload'], default='all')
    args = parser.parse_args(); r = ToolRun(args.output)
    if args.phase == 'all':
        for method in (r.prepare, r.diagnostics, r.operations, r.purchasing, r.finish): method()
    else:
        getattr(r, args.phase)()


if __name__ == '__main__':
    main()
