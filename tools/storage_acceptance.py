"""S1 native storage and pose acceptance; explicit test saves only, no replay after unknown outcomes."""
import argparse
import json
from tools.trade_acceptance import TradeRun


class StorageRun(TradeRun):
    def layout(self, container=None):
        return self.call('storage.layout', {'container_id': container} if container else {})

    def container_for(self, owner):
        return self.until(lambda: next((c for c in self.layout()['containers'] if owner in c['owner_item_ids']), None))

    def open(self, owner):
        self.call('storage.open', {'item_id': owner})
        return self.container_for(owner)

    def position(self, owner, x, y):
        def choose(state):
            windows = state['windows']
            w = next(w for w in windows['entries'] if owner in w.get('owner_item_ids', []))
            action = next(a for a in w['actions'] if a.startswith('window_move:'))
            return {'action_id': action, 'value': json.dumps({'dx': windows['screen_width']*x-w['bounds']['x'],
                                                             'dy': windows['screen_height']*y-w['bounds']['y']})}
        current=choose(self.query())
        delta=json.loads(current['value'])
        if abs(delta['dx'])<.5 and abs(delta['dy'])<.5:
            return {'status':'already_at_requested_position','delta':delta}
        return self.current_action(choose)

    def stack(self, identifier):
        before={i['item_id'] for i in self.query('items')}
        self.call('developer.f9.execute', {'name':'Open Debug Spawner'})
        def window(): return next(w for w in self.call('developer.ui')['windows'] if w['window_id']=='debug_item_spawner')
        w=window();f=next(c for c in w['controls'] if c['kind']=='input')
        self.call('developer.ui.action', {'window_id':w['window_id'],'control_id':f['id'],'value':identifier})
        w=window();toggle=next(c for c in w['controls'] if c['kind']=='toggle' and c['text']=='Stack x10')
        self.call('developer.ui.action', {'window_id':w['window_id'],'control_id':toggle['id'],'value':'true'})
        w=window();cell=next(c for c in w['controls'] if c['kind']=='pointer_click' and c['text']==identifier)
        self.call('developer.ui.action', {'window_id':w['window_id'],'control_id':cell['id']})
        w=window();toggle=next(c for c in w['controls'] if c['kind']=='toggle' and c['text']=='Stack x10')
        self.call('developer.ui.action', {'window_id':w['window_id'],'control_id':toggle['id'],'value':'false'})
        self.call('developer.close_windows')
        return self.until(lambda: next((i for i in self.query('items') if i['item_id'] not in before),None))

    def transfer(self, item, container, count=None, pose=None):
        args={'item_id':item,'container_id':container}
        if count is not None:args['count']=count
        if pose is not None:args['pose']=pose
        self.call('items.move.preview',args)
        result=self.call('items.move',args);assert result['verified']
        return result

    @staticmethod
    def expected_cells(shape, x, y, orientation, flipped):
        w,h=shape['width'],shape['height'];cells=set()
        for v,line in enumerate(shape['native_mask']):
            for u,value in enumerate(line):
                if not value:continue
                a=w-1-u if flipped else u;b=v
                a,b=[(a,b),(b,w-1-a),(w-1-a,h-1-b),(h-1-b,a)][orientation]
                cells.add((x+a,y+b))
        return cells

    def run(self):
        result={'created':self.call('saves.new_test',{'name':'APIbridge-test-s1-20261107'})}
        self.until(lambda:len(self.query('items'))>=15)
        self.write('scan.json',self.call('developer.console.execute',{'command':'mod-scan','arguments':['apibridge']}))
        initial=self.layout();self.write('layout-initial.json',initial)
        assert any(c['kind']=='slot' for c in initial['containers'])
        stock=self.item('放大镜')['container_id'];root=self.item('储藏区')['item_id'];waist=self.item('腰包')['item_id']
        a=self.spawn('toolbox')[0]['item_id'];b=self.spawn('toolbox')[0]['item_id']
        cutter=self.spawn('box_cutter')[0]['item_id'];pistol=self.spawn('handmade_pistol')[0]['item_id']
        ammo=self.stack('apibridge.stack_sample');assert ammo['count']==10
        result['stack_sample']='Official-directory registered developer sample, native split/merge; ordinary ammo remains nonstackable.'
        result['same_name_distinct_instances']=[a,b]
        # Both boxes stay in main stock. Slot-specific tool restrictions remain native.
        for owner,pos in ((a,.38),(b,.70)):
            self.open(owner);self.position(owner,pos,.50)
        def slots(owner):return [c for c in self.layout()['containers'] if owner in c['owner_item_ids']]
        ac=next(c for c in slots(a) if self.call('storage.accepts',{'item_id':cutter,'container_id':c['container_id']})['placement_available'])
        bc=next(c for c in slots(b) if self.call('storage.accepts',{'item_id':cutter,'container_id':c['container_id']})['placement_available'])
        assert all(not self.call('storage.accepts',{'item_id':b,'container_id':c['container_id']})['placement_available'] for c in slots(a))
        wrong=next(c for c in slots(a) if not self.call('storage.accepts',{'item_id':ammo['item_id'],'container_id':c['container_id']})['placement_available'])
        self.negative('items.move',{'item_id':ammo['item_id'],'container_id':wrong['container_id']})
        result['stock_to_box']=self.transfer(cutter,ac['container_id'])
        result['box_to_box']=self.transfer(cutter,bc['container_id'])
        result['box_contents']=self.layout(bc['container_id'])
        self.close_item_window(b);self.close_item_window(a)
        closed=self.layout(bc['container_id'])['containers'][0]
        assert closed['layout_complete'] and closed['items'][0]['item_id']==cutter and not closed['action_exposed']
        self.negative('items.move',{'item_id':cutter,'container_id':stock})
        result['closed_box_contents']=closed
        self.open(b);self.position(b,.70,.50);result['box_to_stock']=self.transfer(cutter,stock);self.close_item_window(b)
        rc=self.open(root);self.position(root,.02,.50)
        covered=self.layout();self.write('layout-occluded.json',covered);assert all(c['layout_complete'] for c in covered['containers'])
        shape=self.item(pistol)['shape'];assert any(0 in line for line in shape['native_mask'])
        poses=[]
        for flipped in (False,True):
            for orientation in range(4):
                pose={'x':1,'y':1,'orientation':orientation,'flipped':flipped}
                moved=self.transfer(pistol,rc['container_id'],pose=pose)
                expected=self.expected_cells(shape,1,1,orientation,flipped)
                actual={(c['x'],c['y']) for c in moved['result_occupied_cells']};assert actual==expected
                view=self.layout(rc['container_id'])['containers'][0]
                piece=next(i for i in view['items'] if i['item_id']==pistol)
                assert {(c['x'],c['y']) for c in piece['occupied_cells']}==expected
                assert all(c['state']=='occupied' and c['item_id']==pistol for c in view['cells'] if (c['x'],c['y']) in expected)
                poses.append({'pose':pose,'cells':sorted(expected)})
        result['eight_poses']=poses
        self.negative('items.move.preview',{'item_id':pistol,'container_id':rc['container_id'],'pose':{'x':999,'y':999}})
        self.negative('items.move',{'item_id':pistol,'container_id':rc['container_id'],'item_token':'stale','pose':{'x':0,'y':0}})
        self.negative('items.move',{'item_id':pistol,'container_id':rc['container_id'],'container_token':'stale','pose':{'x':0,'y':0}})
        self.transfer(pistol,stock)
        split=self.transfer(ammo['item_id'],rc['container_id'],3,{'x':1,'y':1})
        child=split['result_item_id'];assert self.item(child)['count']==3 and self.item(ammo['item_id'])['count']==7
        result['cross_inventory_split']=split
        result['merge_to_stock']=self.transfer(child,stock);assert self.item(ammo['item_id'])['count']==10
        split=self.transfer(ammo['item_id'],stock,2,{'x':10,'y':8})
        assert self.item(split['result_item_id'])['count']==2
        result['same_inventory_split']=split
        self.transfer(split['result_item_id'],rc['container_id'])
        self.transfer(ammo['item_id'],rc['container_id'])
        stack=next(i for i in self.layout(rc['container_id'])['containers'][0]['items'] if i['label']==ammo['label'])
        assert stack['count']==10
        result['stack_merge']=self.transfer(stack['item_id'],stock)
        ammo=self.item(result['stack_merge']['result_item_id']);assert ammo['count']==10
        self.close_item_window(root)
        assert self.layout(rc['container_id'])['containers'][0]['layout_complete']
        wc=self.open(waist);self.position(waist,.38,.50)
        for y in range(3):
            for x in range(3):self.transfer(ammo['item_id'],wc['container_id'],1,{'x':x,'y':y})
        full=self.layout(wc['container_id'])['containers'][0];assert len(full['items'])==9
        bandage=self.item('外用药膏绷带')['item_id']
        self.negative('items.move.preview',{'item_id':bandage,'container_id':wc['container_id']})
        self.negative('items.move',{'item_id':bandage,'container_id':wc['container_id'],'pose':{'x':0,'y':0}})
        result['full_container']=full
        self.close_item_window(waist)
        result['ui_key_mouse_simulation']=False
        self.write('summary.json',result)
        (self.output/'PASS.txt').write_text('S1 live closed inventory, native tag restrictions, stock/box/box transfers, eight poses, splits, merges, full/stale rejection passed.\n',encoding='utf-8')
        return result


def main():
    p=argparse.ArgumentParser();p.add_argument('--output',default='.local/s012-20261107/storage');args=p.parse_args()
    r=StorageRun(args.output)
    try:print(json.dumps(r.run()['created'],ensure_ascii=False))
    except Exception as e:
        r.write('failure.json',{'error':str(e)});raise


if __name__=='__main__':main()
