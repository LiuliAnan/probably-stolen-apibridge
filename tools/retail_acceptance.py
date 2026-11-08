"""S2 native showcase attraction, procurement, replenishment and reconciled trading day."""
import argparse
import json
from tools.storage_acceptance import StorageRun


class RetailRun(StorageRun):
    def shelf(self):
        return self.call('showcase.inspect')

    def shelf_move(self, item, action='stock', count=None, pose=None):
        args={'item_id':item,'action':action}
        if count is not None:args['count']=count
        if pose is not None:args['pose']=pose
        result=self.call('showcase.move',args);assert result['verified']
        if action=='replenish':
            notice='当日营业开始后放入展示柜的物品，要到第二天才会生效。请在开店前布置好展示柜。'
            if any(t['text']==notice for t in self.query('texts')):
                self.labelled_button('确认')
        return result

    def full_shelf(self):
        shelf=self.shelf();assert shelf['observed_empty']
        grid=self.layout(shelf['container_id'])['containers'][0]
        cells=[c for c in grid['cells'] if c['state']=='empty']
        samples=[self.stack('apibridge.stack_sample')['item_id'] for _ in range((len(cells)+9)//10)]
        placed=[]
        for n,c in enumerate(cells):
            moved=self.shelf_move(samples[n//10],count=1,pose={'x':c['x'],'y':c['y']})
            placed.append(moved['result_item_id'])
        full=self.shelf();assert len(full['goods'])==len(cells)
        self.negative('showcase.move',{'item_id':self.item('外用药膏绷带')['item_id'],'action':'stock'})
        self.write('showcase-full.json',full)
        for item in placed:self.shelf_move(item,'withdraw')
        assert self.shelf()['observed_empty']
        return {'filled_cells':len(cells),'sample':'explicit development sample; removed before natural queue generation'}

    def finish_night(self, day):
        if self.inspect()['store_state']==1:self.call('shop.control',{'action':'close'})
        self.until(lambda:self.query()['store_state']==0)
        self.until(lambda:any(a['id'].startswith('bedroll:') for a in self.query('actions')))
        self.action('bedroll')
        self.until(lambda:self.call('shop.report')['closing_panel_open'])
        closing=self.call('shop.report')
        self.labelled_button('结束营业')
        self.until(lambda:self.query('run')['day_counter']>day,35)
        self.until(lambda:self.call('shop.report')['night_report_open'])
        night=self.call('shop.report')
        self.labelled_button('关闭窗口（原版按钮）')
        return {'closing':closing,'night':night}

    def run_retail(self):
        result={'created':self.call('saves.new_test',{'name':'APIbridge-test-s2-20261107'})}
        self.until(lambda:len(self.query('items'))>=15)
        self.write('scan.json',self.call('developer.console.execute',{'command':'mod-scan','arguments':['apibridge']}))
        baseline=self.call('speed.get');self.write('speed-before.json',baseline)
        try:
            self.call('speed.set',{'global':4,'dialogue':4,'queue':4,'instant_text':True})
            self.call('developer.f9.execute',{'name':'Add 10000 Credit'});self.call('developer.close_windows')
            result['capacity_test']=self.full_shelf()
            # Native source/container constraints; no invented blanket allow-list.
            shelf=self.shelf();refused=[]
            for i in self.query('items'):
                if i['location']!='stock':continue
                check=self.call('storage.accepts',{'item_id':i['item_id'],'container_id':shelf['container_id']})
                if not check['native_admission']:
                    self.negative('showcase.move',{'item_id':i['item_id'],'action':'stock'})
                    refused.append({'item_id':i['item_id'],'label':i['label']});break
            result['native_ineligible_samples']=refused
            food=next(i['item_id'] for i in self.query('items') if i['label']=='“泥炭”合成肉')
            result['stock_before_open']=self.shelf_move(food,pose={'x':0,'y':0})
            result['withdraw_before_open']=self.shelf_move(food,'withdraw')
            result['restock_before_open']=self.shelf_move(food,'replenish',pose={'x':0,'y':0})
            result['opening_shelf']=self.shelf()
            day=self.query('run')['day_counter']
            self.call('shop.control',{'action':'open'});self.until(lambda:self.inspect()['store_state']==1)
            result['natural_queue_count']=self.inspect()['queue_count']
            # Original factory clients only prepare repeatable purchase/counter coverage; natural attracted visitors stay intact.
            for kind in ('hungry_buyer','food_supplier','stamp_seller'):self.call('developer.trade.enqueue',{'kind':kind})
            result['ledger_start']=self.call('shop.ledger.start')
            t=self.next_customer();assert t['intent']=='SELL'
            offered=next(g['item_id'] for g in t['goods'] if not g['owned'])
            self.negative('showcase.move',{'item_id':offered,'action':'stock'})
            result['single_buy']=self.buy_one(offered)
            result['single_arrangement']=self.arrange(offered)
            self.leave(t['customer_id'])
            t=self.next_customer();assert t['wholesale']['available']
            self.call('shop.control',{'action':'close_trade'})
            bulk=[g['item_id'] for g in self.inspect()['goods'] if not g['owned']]
            for item in bulk:self.stage(item)
            self.call('shop.control',{'action':'greet','customer_id':t['customer_id']})
            self.until(lambda:self.inspect()['wholesale']['available']);t=self.inspect()
            result['wholesale']=self.call('trade.wholesale',{'customer_id':t['customer_id'],'expected_price':t['wholesale_total']})
            result['bulk_arrangement']=[self.arrange(item) for item in bulk]
            self.leave(t['customer_id'])
            t=self.next_customer();assert t['intent']=='BUY'
            for item in bulk:
                sale=self.sell_candidate(item)
                if sale:result['counter_sale']=sale;break
            assert result.get('counter_sale')
            self.leave(t['customer_id'])
            served=[];attracted=[]
            for _ in range(35):
                t=self.next_customer()
                if t is None:break
                entry={'customer_id':t['customer_id'],'name':t['customer_name'],'intent':t['intent'],'header':t['header'],
                       'texts':t['negotiation_texts'],'dialogue':t['dialogue_history']}
                if t['intent']=='BUY' and t['header']:
                    # This subtitle exists only when the original UI shows the attraction reason.
                    shelf=self.shelf();self.write('attracted-before-sale.json',{'customer':t,'shelf':shelf})
                    for g in shelf['goods']:
                        sale=self.sell_candidate(g['item_id'])
                        if sale:
                            after=self.shelf();assert all(x['item_id']!=g['item_id'] for x in after['goods'])
                            entry['sale']=sale;entry['shelf_after']=after
                            # Replenish from the actual bought wholesale goods, preserving instance/ownership.
                            available={i['item_id'] for i in self.query('items')}
                            refill=next((i for i in bulk if i in available),None)
                            if refill is None:
                                refill=next(i['item_id'] for i in self.query('items') if i['label']=='“泥炭”合成肉' and i['location']=='stock')
                            self.call('shop.control',{'action':'close_trade'})
                            entry['replenish']=self.shelf_move(refill,'replenish')
                            assert any(x['item_id']==refill for x in self.shelf()['goods'])
                            attracted.append(entry);break
                elif t['intent'] in ('SELL','SELLNBUY'):
                    goods=[g for g in t['goods'] if not g['owned']]
                    if goods:
                        entry['buy']=self.buy_one(goods[0]['item_id']);self.arrange(goods[0]['item_id'])
                self.leave(t['customer_id']);served.append(entry)
            else:raise RuntimeError('Natural queue did not drain')
            assert attracted,'No natural showcase-attracted customer sale observed'
            t=self.inspect();assert t['queue_count']==0 and t['customer_id'] is None
            result['served']=served;result['natural_showcase_sales']=attracted
            result['before_close_ledger']=self.call('shop.ledger')
            assert result['before_close_ledger']['cash_reconciled']
            result['night']=self.finish_night(day)
            result['ledger']=self.call('shop.ledger');assert result['ledger']['cash_reconciled']
            assert result['ledger']['nightly_services']
            first=self.call('shop.ledger');second=self.call('shop.ledger')
            assert len(first['transactions'])==len(second['transactions']) and first['actual_cash']==second['actual_cash']
            result['no_duplicate_ledger_read']=True
        finally:
            restored=self.call('speed.restore');self.write('speed-restored.json',restored)
            keys=['Enabled','SpeedMultiplier','QueueDelayMultiplier','ClientAnimEnabled','ClientArriveSpeed','ClientLeaveSpeed','GlobalSpeedEnabled','GlobalSpeedMultiplier','InstantText']
            assert all(restored[k]==baseline[k] for k in keys) and restored['actual_time_scale']==1
        result['ui_key_mouse_simulation']=False
        self.write('summary.json',result)
        (self.output/'PASS.txt').write_text('Native full showcase capacity, buy/wholesale, natural attracted counter sale, replenishment and reconciled overnight ledger passed.\n',encoding='utf-8')
        return result


def main():
    p=argparse.ArgumentParser();p.add_argument('--output',default='.local/s012-20261107/retail');args=p.parse_args()
    r=RetailRun(args.output)
    try:print(json.dumps(r.run_retail()['created'],ensure_ascii=False))
    except Exception as e:r.write('failure.json',{'error':str(e),'state':r.bridge.state()});raise


if __name__=='__main__':main()
