"""One complete native trading day. Only explicit test saves; retain every receipt and stop on unknown outcomes."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import time
from host.tasks import Task
from tools.water_acceptance import WaterRun, ReceiptError


class TradeRun(WaterRun):
    def flow(self, steps, name='native trade transition'):
        task = Task(self.bridge, steps, name)
        while task.status == 'running':
            task.tick()
            self.write('active-task.json', task.snapshot())
            time.sleep(.25)
        snapshot = task.snapshot()
        self.last_flow_state = task.last_state
        self.write('task-' + task.id + '.json', snapshot)
        if task.status != 'completed':
            raise RuntimeError('Task stopped; inspect task receipt: ' + json.dumps(snapshot, ensure_ascii=False))
        return snapshot

    def write(self, name, value):
        (self.output / name).write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding='utf-8')

    def inspect(self):
        return self.call('trade.inspect')

    def idle(self, timeout=35):
        end = time.monotonic() + timeout
        while time.monotonic() < end:
            t = self.inspect()
            if t['customer_id'] is None or t['arrived'] and not t['dialogue_active'] and not t.get('readiness',{}).get('dialogue_flow_pending'):
                return t
            actions = self.query('actions')
            advance = [a for a in actions if a['id'].startswith('advance:')]
            if advance:
                self.action('advance')
            time.sleep(.25)
        raise RuntimeError('Customer conversation pending: inspect saved state before continuing')

    def next_customer(self, fixture=None):
        if fixture:
            self.call('developer.trade.enqueue', {'kind': fixture})
        self.flow([{'kind':'customer.next', 'timeout':180}], '迎接当前或下一位原版顾客')
        # Use the coherent observation that satisfied customer.next. A story visitor can
        # depart between that observation and another query while more visitors remain.
        t = self.last_flow_state['trade']
        return t if t['customer_id'] is not None else None

    def leave(self, customer):
        self.flow([{'kind':'customer.leave','customer_id':customer,'timeout':180}], '等待原版送客和到离店锁释放')
        return self.idle()

    def stage(self, item, side='back'):
        t = self.inspect()
        return self.call('trade.stage', {'item_id': item, 'side': side, 'customer_id': t['customer_id']})

    def prepare_wholesale(self, customer):
        # The negotiation tablet can permanently cover some offered items. Close it
        # before requiring the complete actionable counter projection.
        self.flow([{'kind':'trade.close','timeout':120},
            {'kind':'wait','timeout':60,'until':[
                {'path':'state.trade.customer_id','eq':customer},
                {'path':'state.trade.readiness.counter_goods_complete','eq':True},
                {'path':'state.trade.readiness.dialogue_flow_pending','eq':False}]}], '打开柜台并核对整批商品')
        t=self.inspect();assert t['customer_id']==customer
        bulk=[g['item_id'] for g in t['goods'] if not g['owned']]
        assert bulk
        for item in bulk:self.stage(item)
        self.call('shop.control',{'action':'greet','customer_id':customer})
        t=self.until(lambda:(lambda row:row if row['customer_id']==customer and row['wholesale']['available'] else None)(self.inspect()),60)
        assert all(g['side']=='back' for g in t['goods'] if not g['owned'])
        return bulk,t

    def quote(self, item):
        return self.until(lambda: next((g for g in self.inspect()['goods'] if g['item_id'] == item and g.get('offer') is not None), None))

    def buy_one(self, item):
        self.stage(item)
        g = self.quote(item)
        t = self.inspect()
        self.until(lambda: self.inspect()['primary']['available'])
        result = self.call('trade.buy', {'item_id': item, 'customer_id': t['customer_id'], 'expected_price': g['offer']})
        assert result['verified']
        return result

    def arrange(self, item):
        self.flow([{'kind':'trade.close','timeout':120}], '等待柜台可整理')
        t = self.inspect()
        row = self.item(item)
        if row['container_id'] != t['containers']['stock']:
            self.move(item, t['containers']['stock'])
        state = self.query()
        row = next(i for i in state['items'] if i['item_id'] == item)
        inv = next(c for c in state['inventory']['containers'] if c['container_id'] == row['container_id'])
        cap = inv['capacity']; shape = row['shape']; occupied = set()
        for other in state['items']:
            if other['container_id'] != row['container_id'] or other['item_id'] == item:
                continue
            s = other['shape']
            occupied.update((s['min_x']+x, s['min_y']+y) for y,line in enumerate(s['native_mask']) for x,v in enumerate(line) if v)
        for y in range(cap['height']-shape['height']+1):
            for x in range(cap['width']-shape['width']+1):
                if (x,y) == (shape['min_x'],shape['min_y']):
                    continue
                cells = {(x+dx,y+dy) for dy,line in enumerate(shape['native_mask']) for dx,v in enumerate(line) if v}
                if cells & occupied or any(cap['native_mask'][cy][cx] != 0 for cx,cy in cells):
                    continue
                try:
                    result = self.move(item, row['container_id'], {'x':x,'y':y,'orientation':0,'flipped':False})
                except ReceiptError as error:
                    # Covered cells are unknown. Only native preflight rejection is safe to try elsewhere.
                    if error.receipt['status']=='rejected' and error.receipt['data'].get('error')=='no_native_slot_for_full_requested_quantity':
                        continue
                    raise
                assert result['verified']
                return result
        raise RuntimeError('No alternative native grid placement for purchased item')

    def sell_candidate(self, item):
        self.flow([{'kind':'trade.close','timeout':120}], '打开可操作库存后准备售卖')
        self.until(lambda:any(row['item_id']==item for row in self.query('items')),30)
        t = self.inspect(); customer = t['customer_id']
        self.move(item, t['containers']['back'])
        self.idle()
        g = self.until(lambda: next((g for g in self.inspect()['goods'] if g['item_id'] == item and g['side']=='back'), None))
        if g.get('refusal') or g.get('offer') is None:
            self.move(item, t['containers']['stock'])
            return None
        self.until(lambda: self.inspect()['primary']['available'])
        self.call('trade.select', {'item_id':item, 'customer_id':customer})
        time.sleep(.25)
        result = self.call('trade.sell', {'item_id':item, 'customer_id':customer, 'expected_price':g['offer']})
        assert result['verified']
        return result

    def run_day(self):
        result = {'created':self.call('saves.new_test', {'name':'APIbridge-test-trade-skip-20261107'})}
        self.until(lambda: len(self.query('items')) >= 15)
        self.write('scan.json', self.call('developer.console.execute', {'command':'mod-scan','arguments':['apibridge']}))
        baseline = self.call('speed.get')
        self.write('speed-before.json', baseline)
        try:
            self.call('speed.set', {'global':4,'dialogue':4,'queue':4,'instant_text':True})
            self.call('developer.f9.execute', {'name':'Add 10000 Credit'})
            self.call('developer.close_windows')
            magnifier = next(i['item_id'] for i in self.query('items') if i['label']=='放大镜')
            start_day = self.query('run')['day_counter']
            self.call('shop.control', {'action':'open'})
            self.until(lambda: self.inspect()['store_state'] == 1)
            # Fixed original factory clients provide reproducible coverage; keep the natural queue intact.
            result['natural_queue_count'] = self.inspect()['queue_count']
            for kind in ('hungry_buyer','food_supplier','stamp_seller'):
                self.call('developer.trade.enqueue',{'kind':kind})
            t = self.next_customer()
            self.call('developer.inspection.samples')
            t=self.inspect()
            goods = [g for g in t['goods'] if not g['owned']]
            assert len(goods)>=1
            inspections=[]
            for g in goods:
                assert not self.call('inspection.read',{'item_id':g['item_id']})['available']
                evidence=self.use(magnifier,g['item_id'])['magnifier']
                assert evidence['available'] and evidence['family']=='food_stamp' and not evidence['vision_model_used']
                other=next((x['item_id'] for x in goods if x['item_id']!=g['item_id']),magnifier)
                assert not self.call('inspection.read',{'item_id':other})['available']
                assert self.call('inspection.read',{'item_id':g['item_id']})['item_id']==g['item_id']
                inspections.append(evidence)
                self.call('inspection.close')
                assert not self.call('inspection.read',{'item_id':g['item_id']})['available']
            result['prepurchase_inspections']=inspections
            assert any(i['assessment']=='visible_anomaly_observed' for i in inspections)
            assert any(i['assessment']=='matches_audited_visible_patterns' for i in inspections)
            item=goods[0]['item_id']; self.stage(item); g=self.quote(item)
            self.negative('trade.buy',{'item_id':item,'customer_id':'customer:stale','expected_price':g['offer']})
            self.negative('trade.buy',{'item_id':item,'customer_id':t['customer_id'],'expected_price':g['offer']+1})
            self.call('developer.f9.execute',{'name':'Set Credit to 0'});self.call('developer.close_windows')
            self.negative('trade.buy',{'item_id':item,'customer_id':t['customer_id'],'expected_price':g['offer']})
            assert self.inspect()['cash']==0 and not next(x for x in self.inspect()['goods'] if x['item_id']==item)['owned']
            self.call('developer.f9.execute',{'name':'Add 10000 Credit'});self.call('developer.close_windows')
            self.until(lambda:self.inspect()['primary']['available'])
            result['single_buy']=self.call('trade.buy',{'item_id':item,'customer_id':t['customer_id'],'expected_price':g['offer']})
            result['single_arrangement']=self.arrange(item)
            self.leave(t['customer_id'])
            t=self.next_customer()
            assert t['wholesale']['available']
            bulk,t=self.prepare_wholesale(t['customer_id'])
            result['wholesale_quote']=t['wholesale_total']
            self.negative('trade.wholesale',{'customer_id':t['customer_id'],'expected_price':t['wholesale_total']+1})
            result['wholesale']=self.call('trade.wholesale',{'customer_id':t['customer_id'],'expected_price':t['wholesale_total']})
            assert len(result['wholesale']['goods'])==len(bulk) and result['wholesale']['verified']
            result['bulk_arrangement']=[self.arrange(item) for item in bulk]
            self.leave(t['customer_id'])
            t=self.next_customer()
            assert '食物' in ''.join(t['negotiation_texts'])
            result['customer_demand']=t
            wrong=next(i['item_id'] for i in self.query('items') if i['label']=='一卷厕纸')
            self.move(wrong,t['containers']['back']);self.idle()
            self.until(lambda:next((g.get('refusal') for g in self.inspect()['goods'] if g['item_id']==wrong),None))
            cash=self.inspect()['cash']
            self.negative('trade.sell',{'item_id':wrong,'customer_id':t['customer_id'],'expected_price':1})
            assert self.inspect()['cash']==cash
            self.move(wrong,t['containers']['stock'])
            result['demand_sale']=None
            for item in bulk:
                if any(i['item_id']==item for i in self.query('items')):
                    sale=self.sell_candidate(item)
                    if sale:result['demand_sale']=sale;break
            assert result['demand_sale']
            self.leave(t['customer_id'])
            served=[]
            # Finish the whole remaining natural queue, recording deliberate no-match exits.
            for _ in range(30):
                t=self.next_customer()
                if t is None:break
                entry={'customer_id':t['customer_id'],'name':t['customer_name'],'intent':t['intent'],'demand':t['negotiation_texts'],'history':t['dialogue_history']}
                if t['intent'] in ('SELL','SELLNBUY'):
                    offered=[g for g in t['goods'] if not g['owned']]
                    if offered:entry['trade']=self.buy_one(offered[0]['item_id'])
                elif t['intent']=='BUY':
                    # Present visible ordinary stock; native demand/refusal decides eligibility.
                    for i in self.query('items'):
                        if i['location']!='stock' or i['label'] in ('储藏区','腰包','放大镜','标签打印机') or '霓虹灯牌' in i['label']:continue
                        sale=self.sell_candidate(i['item_id'])
                        if sale:entry['trade']=sale;break
                self.leave(t['customer_id']);served.append(entry)
            else:raise RuntimeError('Queue did not drain within 30 customers')
            result['remaining_customers']=served
            t=self.inspect();assert t['queue_count']==0 and t['customer_id'] is None
            result['before_close']=t
            self.call('shop.control',{'action':'close'})
            self.until(lambda:self.query()['store_state']==0)
            self.until(lambda:any(a['id'].startswith('bedroll:') for a in self.query('actions')))
            self.action('bedroll')
            self.until(lambda:self.call('shop.report')['closing_panel_open'])
            result['closing_report']=self.call('shop.report')
            self.labelled_button('结束营业')
            self.until(lambda:self.query('run')['day_counter']>start_day,35)
            self.until(lambda:self.call('shop.report')['night_report_open'])
            result['night_report']=self.call('shop.report')
            assert result['night_report']['night_report_texts']
            self.labelled_button('日历')
            result['report_on_other_tab']=self.call('shop.report')
            assert not result['report_on_other_tab']['night_report_open'] and not result['report_on_other_tab']['night_report_texts']
            self.labelled_button('夜间报告')
            assert self.call('shop.report')['night_report_open']
            self.labelled_button('关闭窗口（原版按钮）')
            result['report_after_close']=self.call('shop.report')
            assert not result['report_after_close']['night_report_open'] and not result['report_after_close']['night_report_texts']
            result['day_after']=self.query('run')['day_counter']
        finally:
            restored=self.call('speed.restore');self.write('speed-restored.json',restored)
            keys=['Enabled','SpeedMultiplier','QueueDelayMultiplier','ClientAnimEnabled','ClientArriveSpeed','ClientLeaveSpeed','GlobalSpeedEnabled','GlobalSpeedMultiplier','InstantText']
            assert all(restored[k]==baseline[k] for k in keys) and restored['actual_time_scale']==1
        result['ui_key_mouse_simulation']=False
        self.write('summary.json',result)
        (self.output/'PASS.txt').write_text('Native full trading day, purchase, wholesale, demand sale, placement, prepurchase magnifier, close and overnight report verified.\n',encoding='utf-8')
        return result


def main():
    parser=argparse.ArgumentParser();parser.add_argument('--output',default='.local/trade-acceptance-'+time.strftime('%Y%m%d-%H%M%S'));args=parser.parse_args()
    run=TradeRun(args.output)
    try:
        result=run.run_day()
        print(json.dumps({'output':str(run.output),'slot':result['created']['slot_id'],'day_after':result['day_after'],'wholesale_count':len(result['wholesale']['goods']),'remaining_customers':len(result['remaining_customers'])},ensure_ascii=False))
    except Exception as ex:
        run.write('failure.json',{'error':str(ex),'state':run.bridge.state()})
        raise


if __name__=='__main__':main()
