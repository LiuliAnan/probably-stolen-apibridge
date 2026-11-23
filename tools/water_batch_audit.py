"""Audit a captured G3B small-batch acceptance directory, without contacting the game."""
from __future__ import annotations

import argparse
from decimal import Decimal
import json
from pathlib import Path
import re


def require(ok, code):
    if not ok:
        raise ValueError(code)


def pct(display):
    require(isinstance(display, str) and re.fullmatch(r'\d{1,3}(?:[.,]\d{1,4})?%', display), 'invalid_native_purity_display')
    value = Decimal(display[:-1].replace(',', '.'))
    require(0 <= value <= 100, 'purity_out_of_range')
    return value


def audit(folder):
    def read(tag):
        return json.loads((folder / f'{tag}.json').read_text(encoding='utf-8-sig'))

    def evidence(tag, op, status='completed', bound=None):
        receipt = read(tag + '-receipt')
        intent = read(tag + '-intent')
        request = receipt['request']
        require(receipt['operation'] == request['operation'] == intent['op'] == op and receipt['status'] == status
                and receipt['request_id'] == request['request_id'] == intent['request_id']
                and receipt['session_id'] == request['session_id'] == intent['session_id']
                and request['args'] == intent['args'] and (bound is None or receipt['session_id'] == bound),
                'receipt_binding_or_status_mismatch:' + tag)
        return receipt

    new = evidence('new', 'saves.new_test')['data']
    require(new['verified'] is True and new['name'].startswith('APIbridge-test-water-g3b-')
            and new['selection']['scenario_id'] == 'water_merchant' and new['skip_intro'] is True, 'not_a_native_water_test_save')
    batch, binding = read('batch'), read('binding')
    session, target, persistent = binding['session_id'], batch['target'], batch['persistent']
    run, slot = binding['run_id'], new['slot_id']
    require(binding['slot_id'] == slot and binding['approved_sale_test_name'] == new['name']
            and isinstance(persistent, str) and persistent.startswith('saved-item:'), 'wrong_bound_slot_or_batch_identity')
    initial = evidence('batch-identities-before', 'items.identities', bound=session)['data']
    same = [row for row in initial['entries'] if row['item_id'] == target]
    require(initial['run_id'] == run and initial['slot_id'] == slot and len(same) == 1
            and same[0]['persistent_id'] == persistent and same[0]['unique_in_observed_inventory'] is True
            and same[0]['count'] == 1, 'initial_batch_identity_missing')

    pre = evidence('measure-before', 'items.use', 'invoked', session)
    use = evidence('apply-micro', 'items.use', 'invoked', session)
    post = evidence('measure-after', 'items.use', 'invoked', session)
    a, z = pre['data']['diagnostic'], post['data']['diagnostic']
    require(all(d['available'] is True and d['item_id'] == target and d['source'] == 'actual_native_water_strip_panel'
                for d in (a, z)) and [a['tool_item_id'], z['tool_item_id']] == batch['strips']
            and a['tool_item_id'] != z['tool_item_id'] and a['scan_sequence'] < z['scan_sequence']
            and all(r['request']['args']['target_item_id'] == target and r['request']['args']['item_id'] == d['tool_item_id']
                    for r, d in ((pre, a), (post, z)))
            and pre['finished_at_ms'] <= use['finished_at_ms'] <= post['finished_at_ms'], 'not_two_measurements_of_one_batch')
    require(use['request']['args']['item_id'] == batch['micro'] and use['request']['args']['target_item_id'] == target
            and use['data']['inventory_delta']['observed_change'] is True
            and pct(a['purity_display']) < Decimal('98') <= pct(z['purity_display']), 'no_verified_water_improvement')

    shown = evidence('showcase-stock', 'showcase.move', bound=session)['data']
    staged = evidence('stage-same-batch', 'items.move', bound=session)['data']
    require(all(d['verified'] is True and d['result_item_id'] == target and d['moved'] == 1 for d in (shown, staged))
            and shown['destination_container_id'] == staged['source_container_id'], 'display_and_counter_batch_mismatch')
    quote = read('buyer-quote')
    trade = quote['state']['trade']
    counter = [row for row in trade['goods'] if row['side'] == 'back']
    sale = evidence('counter-water-sale', 'trade.sell', bound=session)
    settled, args = sale['data'], sale['request']['args']
    gain, before, after = settled['price'], settled['cash_before'], settled['cash_after']
    require(quote['session_id'] == session and quote['slot_id'] == slot and len(counter) == 1
            and counter[0]['item_id'] == target == args['item_id'] and counter[0]['owned'] is True
            and counter[0]['count'] == 1 and not counter[0]['refusal'] and counter[0]['item_token'] == args['item_token']
            and counter[0]['source'] == 'native_counter_negotiation_UI' and trade['primary']['available'] is True
            and trade['customer_id'] == settled['customer_id'] == args['customer_id']
            and type(gain) is int and gain > 0 and gain == counter[0]['offer'] == args['expected_price'] == after - before
            and settled['verified'] is True and settled['mode'] == 'sell' and before == batch['cash_before']
            and settled['native_callback'] == 'OnSellAllClick_single_staged_item'
            and len(settled['goods']) == 1 and settled['goods'][0]['item_id'] == target
            and settled['goods'][0]['count'] == 1, 'no_verified_cash_from_this_batch')

    checkpoint = evidence('checkpoint-after-sale', 'developer.test.checkpoint', bound=session)['data']
    require(checkpoint['verified'] is True and checkpoint['slot_id'] == slot and checkpoint['name'] == new['name'], 'test_checkpoint_unverified')
    load_tags = list(folder.glob('cold-load-*-receipt.json'))
    require(len(load_tags) == 1, 'expected_one_cold_load_receipt')
    load = evidence(load_tags[0].name.removesuffix('-receipt.json'), 'saves.load')
    cold_session = load['session_id']
    require(cold_session != session and load['data']['verified'] is True and load['data']['actual_slot'] == slot
            and load['data']['run_id'] == run, 'not_a_cold_load_of_the_original_test_run')
    for lt, it, current in (('ledger-after-sale', 'identities-after-sale', session), ('cold-ledger', 'cold-identities', cold_session)):
        ledger = evidence(lt, 'shop.ledger', bound=current)['data']
        inv = evidence(it, 'items.identities', bound=current)['data']
        require(ledger['cash_reconciled'] is True and ledger['unexplained_cash_delta'] == 0
                and ledger['opening_cash'] == before and ledger['actual_cash'] == after and ledger['sales_income'] == gain
                and ledger['transactions'] == [settled] and inv['run_id'] == run and inv['slot_id'] == slot
                and persistent not in {row['persistent_id'] for row in inv['entries']}, 'ledger_or_ownership_mismatch:' + lt)
    cold = read('cold-checked')
    require(cold['original_sale_receipt_found'] is True and cold['request_id'] == sale['request_id'], 'original_sale_receipt_not_verified')
    return {'slot': slot, 'purity_before': a['purity_display'], 'purity_after': z['purity_display'],
            'cash_before': before, 'cash_after': after, 'water_sale_cash': gain, 'unexplained_cash_delta': 0,
            'cold_sale_count': 1, 'request_id': sale['request_id']}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    args = parser.parse_args()
    print(json.dumps(audit(args.folder), ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
