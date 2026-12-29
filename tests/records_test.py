# Quick test on Linux: items written in the official layout are put on a pretend scale, pulled, sent back, and must be identical.
# Then sections, price lists, Excel, and the sales reports. Needs tools/build_linux.sh first, mono, and playwright with chromium. All goods here are made up.
import json,subprocess,os,shutil,socket,tempfile,time,sys
from playwright.sync_api import sync_playwright as P
ROOT=os.path.dirname(os.path.dirname(os.path.abspath(__file__)));os.chdir(ROOT);D=tempfile.mkdtemp();LOG=D+'/sent.bin';bad=[]
def check(ok,what,*more):
    print('OK  ' if ok else 'FAIL',what,*(more if not ok else ()),flush=True)
    if not ok:bad.append(what)
fk=subprocess.Popen([sys.executable,'tests/fake_scale.py','127.0.0.2','127.0.0.1'],stdout=subprocess.DEVNULL,env=dict(os.environ,FAKE_LOG=LOG));time.sleep(1)
L2=lambda c,k,a,b,d,p,o=0:('00L250M%06d%s'%(c,'%03d'%k if k else '-01')+a.ljust(24)+b.ljust(24)+d.ljust(24)+'%08d%08d%08d'%(p,o,0)+'   '+'0'*9+' '*6)
H2=lambda c,k,a,b,p:('00H250M%06d%03d'%(c,k)+a.ljust(30)+b.ljust(30)+'%08d%08d%08d'%(p,0,0)+'   '+'0'*9+' '*18)
H3=lambda c,u,e:('00H350%06d%d0%06d'%(c,u,e)+'0'*21+'01000001').ljust(64,'0')+' '*13+'0'*53
R=[L2(101,1,'لحم عجل','','',4550,4000),H3(101,0,5),L2(102,0,'دجاج','مبرد بلدي','',1800),H3(102,1,0),L2(103,3,'كفتة','سطر تاني من الاسم طويل','وتالت',3000),H3(103,0,0),H2(104,4,'اسم من ثلاثين حرف على الميزان','',2500)]
assert all(len(x)==130 for x in R),[len(x) for x in R]
s=socket.create_connection(('127.0.0.1',3000));s.sendall(''.join(R).encode('cp1256'));s.close();time.sleep(.5);os.remove(LOG)
a=subprocess.Popen(['mono','out/AUREX-SCALE.exe','--test'],stdout=subprocess.PIPE,text=True,env=dict(os.environ,DIBAL_DATA=D+'/data',LC_ALL='C.UTF-8'));u=a.stdout.readline().strip()
def rec():
    d=open(LOG,'rb').read() if os.path.exists(LOG) else b'';return [d[i:i+130].decode('cp1256') for i in range(0,len(d),130)]
try:
  with P() as p:
    b=p.chromium.launch(executable_path=os.environ.get('CHROME'));g=b.new_page(viewport={'width':1366,'height':860});g.set_default_timeout(12000);g.on('pageerror',lambda e:check(False,'page error',e))
    def send(js,asks=1):
        n=len(rec());g.wait_for_timeout(600);g.evaluate('void '+js);g.wait_for_timeout(300)
        for _ in range(asks-1):g.click('dialog[open] #yes');g.wait_for_timeout(300)
        g.click('#yes');g.wait_for_selector('#z',timeout=30000);g.click('#z');return rec()[n:]
    g.goto(u)
    # a new computer: nothing opens without the original password, and it cannot stay the everyday one
    check(g.evaluate("api('setup',{owner:'x',password:'abcdef9'}).then(()=>'in',e=>e.message)")!='in' and g.evaluate("api('load').then(()=>'in',e=>e.message)")!='in','no way in without the original password')
    g.fill('#ow','abcdef9');g.click('#lf button');g.wait_for_function("document.querySelector('.er').textContent");check('الأصلية غلط' in g.inner_text('.er') and not os.path.exists(D+'/data/admin.json'),'a wrong original password is refused')
    g.fill('#ow','test-owner-1');g.click('#lf button');g.wait_for_selector('#pw2');g.fill('#pw','test-owner-1');g.fill('#pw2','test-owner-1');g.click('#lf button');g.wait_for_function("document.querySelector('.er').textContent");check('غير الأصلية' in g.inner_text('.er'),'the new password must be new')
    g.fill('#pw','abcdef9');g.fill('#pw2','abcdef9');g.click('#lf button');g.wait_for_selector('#add1');check(not g.evaluate("api('state')")['first'],'activated once')
    A=open(D+'/data/admin.json',encoding='utf-8-sig').read();check('test-owner' not in A and 'abcdef9' not in A,'no password on disk');open(D+'/data/admin.json','w',encoding='utf-8').write(json.dumps({k:v for k,v in json.loads(A).items() if k!='pc'}));check(g.evaluate("api('state')")['first'],'data copied from another computer asks again');open(D+'/data/admin.json','w',encoding='utf-8').write(A)
    g.evaluate("async()=>{S.pc='127.0.0.2';const s=blank('ملحمة','127.0.0.1','00');s.sec='1';S.scales.push(s);await save();S.cur=0;sub='items';go('items')}")
    g.click('.fil [data-f=rx]');g.wait_for_timeout(400)
    if g.locator('#yes').count():g.click('#yes')
    g.wait_for_function("document.querySelector('#yes')||Cur().items.length",timeout=20000)
    if g.locator('#yes').count():g.click('#yes')
    g.wait_for_function('Cur().items.length==4');check(g.evaluate("Cur().items.map(i=>i.price).join()")=='4550,1800,3000,2500','prices read from the right place')
    back={x[7:13]:x for x in send('run(Cur(),Cur().items,{all:1})') if x[3]=='2'}
    for x in R[:6:2]:check(back[x[7:13]]==x,'L2 identical '+x[7:13],back[x[7:13]],x)
    g.evaluate("async()=>{Cur().long=true;await save()}");x=[x for x in send('run(Cur(),Cur().items.filter(i=>i.code==104),{all:1})') if x[3]=='2'][0];check(x==R[6],'H2 identical',x,R[6])
    g.evaluate("async()=>{Cur().tares=[15,200,0,0,0];await save()}");x=[x for x in send("run(Cur(),[],{setup:['tares']})") if x[2:4]=='Z5'][0]
    check(x[6:36]=='100015200200300000400000500000' and x[36:38]=='10' and x[38:56]=='001000015002000200','tares record',x)
    x=send("run(Cur(),[],{setup:['bc']})");check([y[2:11] for y in x if y[2:4] in('HE','Z3')]==['HE0000013','HE0000011','Z35001'+x[-1][8:11]],'barcode records',x)
    # sections: a new one reaches the scale before the item that moves into it, and only the section of the settings record changes
    g.evaluate("async()=>{Cur().long=false;await save();sub='groups';go('items')}");g.click('#z2');g.fill('#z1 [data-i="0"] label:nth-child(2) input','دجاج');g.click('#zf .b:not([name])');g.wait_for_function('Cur().secs.length==1')
    check(g.evaluate('JSON.stringify(Cur().secs)')=='[{"id":2,"name":"دجاج"}]','section saved')
    g.click('[data-u=items]');g.click('#l tr[data-c="102"]');g.select_option('#se','2');g.fill('#fa','طيور');g.click('#ok');g.wait_for_function('Cur().items.find(i=>i.code==102).fam')
    check(g.evaluate("secWait(Cur(),pay(Cur(),Cur().items.find(i=>i.code==102)))"),'item waits for its section');k=len(rec());g.evaluate('void run(Cur(),[Cur().items.find(i=>i.code==102)])');g.wait_for_timeout(300);g.click('dialog[open] [data-x]');g.wait_for_timeout(700);check(len(rec())==k,'nothing is sent if the sections are refused');x=send('run(Cur(),[Cur().items.find(i=>i.code==102)])',2)
    check([y[2:4] for y in x]==['ZS','ST','SA','L2','H3'],'section records first',[y[2:4] for y in x])
    check(x[0][6:28]=='02'+'دجاج'.ljust(20) and x[0][28:31]=='000' and x[0][31:106].strip()=='' and x[0][106:109]=='000' and x[1][6:].rstrip()=='02' and x[2][6:].rstrip()=='000020','section records',x[:3])
    check(x[3]==R[2],'L2 has no trace of the section or the family',x[3]);check(x[4]==R[3][:45]+'0002'+R[3][49:],'H3 differs only in the section',x[4],R[3])
    check(g.evaluate('dirty(Cur()).filter(i=>i.code==102).length')==0 and not g.evaluate("setupDirty(Cur()).includes('secs')"),'nothing left to send')
    g.click('#rx');g.click('#yes');g.wait_for_function("(d=>d.open&&/وصل/.test(d.innerText)&&d.querySelector('#yes'))(document.querySelector('#d'))",timeout=20000);n=g.evaluate('S.rev');g.click('#yes');g.wait_for_function('S.rev>%d'%n)
    check(g.evaluate('Cur().items.map(i=>[i.code,secOf(Cur(),i),i.fam||""].join(":")).sort().join()')=='101:1:,102:2:طيور,103:1:,104:1:','sections come back from the scale, families stay',g.evaluate('JSON.stringify(Cur().items)'));check(g.evaluate('Cur().sec')=='1','main section kept')
    g.select_option('#fs','2');check(g.locator('#l .it').count()==1,'filter by section');g.select_option('#fs','');g.select_option('#ff1','-');check(g.locator('#l .it').count()==3,'filter by family');g.select_option('#ff1','')
    # price lists: only the price in the item record changes, and going back restores every price
    g.click('[data-u=groups]');g.click('#l2');g.fill('#l1 [data-i="1"] input','جملة');g.click('#lf1 .b:not([type])');g.wait_for_function('Cur().plist.length==2')
    g.click('[data-u=items]');g.click('#l tr[data-c="103"]');g.fill('#pl1','27.50');g.click('#ok');g.wait_for_function('Cur().items.find(i=>i.code==103).ps')
    check(g.evaluate('dirty(Cur()).length')==0,'a price of another list is not a change on the scale')
    g.click('[data-u=groups]');g.click('[data-u1="1"]');g.click('#yes');g.wait_for_function('Cur().pl==1');check(g.evaluate('dirty(Cur()).map(i=>i.code).join()')=='103','only the item with its own price changes')
    x=[y for y in send('run(Cur(),dirty(Cur()))') if y[2:4]=='L2'][0];check(x==R[4][:88]+'00002750'+R[4][96:],'L2 differs only in the price',x,R[4])
    g.evaluate("async()=>{Cur().items.find(i=>i.code==101).price=4700;await save()}")
    g.click('[data-u=groups]');g.click('[data-u1="0"]');g.click('#yes');g.wait_for_function('Cur().pl==0')
    P1='Cur().items.map(i=>[i.code,i.price,prAt(Cur(),i,1)].join(":")).sort().join()';w1='101:4550:4700,102:1800:0,103:3000:2750,104:2500:0'
    check(g.evaluate(P1)==w1,'prices are back',g.evaluate(P1))
    # Excel keeps sections, families and the other price lists
    g.click('[data-u=items]');g.click('#xp');g.wait_for_selector('#d .code');f=g.inner_text('#d .code');g.click('#d [data-x]');F='Cur().items.map(i=>[i.code,i.price,secOf(Cur(),i),i.fam||"",prAt(Cur(),i,1),snap(i)].join(":")).sort().join()';was=g.evaluate(F)
    g.evaluate("async()=>{for(const i of Cur().items){i.fam=undefined;i.ps=undefined}await save()}");g.set_input_files('#file',f);g.click('#yes');g.wait_for_function("Cur().items.some(i=>i.fam)");check(g.evaluate(F)==was,'same after Excel',g.evaluate(F),was)
    g.evaluate("async()=>{useList(Cur(),1);await save()}");g.set_input_files('#file',f);g.wait_for_selector('#d h2');check('قائمة أسعار تانية' in g.inner_text('#d'),'a file of another price list is refused',g.inner_text('#d'));g.click('#d [data-x]');g.evaluate("async()=>{useList(Cur(),0);await save()}")
    g.click('[data-t=sales]');g.click('#gs');g.click('#yes');g.wait_for_selector('#z',timeout=45000);g.click('#z');g.wait_for_selector('#sz')
    g.click('[data-y=ticket]');g.wait_for_timeout(400);check(g.locator('.fx tbody tr').count()==4,'sales by ticket')
    g.click('#sv');check(g.locator('#svr tbody tr').count()==1,'returned line');g.keyboard.press('Escape');g.wait_for_timeout(300)
    check(g.locator('[data-y=fam]').count()==1 and g.locator('[data-y=sec]').count()==1,'sales by family and section')
    g.click('#sz');check('تقرير نهاية اليوم' in g.inner_text('.zr'),'end of day report')
    # settings of one scale: everything can be sent again, and a new address means everything waits to be sent
    g.keyboard.press('Escape');g.evaluate("async()=>{const s=blank('تاني','127.0.0.8','00');s.lock=true;S.scales.push(s);await save();go('home')}");two=g.evaluate("JSON.stringify(S.scales[1])")
    n=len(rec());g.click('[data-gr="0"]');g.wait_for_selector('#cf');check(g.locator('.cfx tbody tr').count()==13 and g.locator('.cfog dt').count()==g.evaluate('OG.flatMap(x=>x[1]).length'),'the settings page shows every setting');g.click('#ca2');g.wait_for_selector('.rp');check(g.locator('.rp input:checked').count()==0,'reprogram starts with nothing ticked');g.click('#rpa');g.check('[name=all]');g.click('#d .b.y');g.wait_for_timeout(300);g.click('#yes');g.wait_for_selector('#z',timeout=30000);g.click('#z');x=[y[2:4] for y in rec()[n:]]
    check('Z3' in x and 'Z5' in x and x.count('L2')+x.count('H2')==4 and x.index('Z3')<min(x.index(k) for k in('L2','H2') if k in x),'reprogram sends the settings, then every item',x)
    # a changed setting never travels with items unless it is ticked
    g.evaluate("async()=>{Cur().tares=[77,0,0,0,0];Cur().items[0].price+=10;await save();go('items');sub='send';items()}");g.wait_for_selector('[data-k=tares]');check(g.locator('[data-k]:checked').count()==0 and g.locator('#pu').is_disabled(),'settings are not ticked');k=len(rec());g.click('#pd');g.click('dialog[open] #yes');g.wait_for_selector('#z',timeout=30000);g.click('#z');y=[v[2:4] for v in rec()[k:]];check(y and not set(y)&{'Z3','Z5','HE'},'only the item was sent',y);check(g.evaluate("setupDirty(Cur()).includes('tares')"),'the setting still waits')
    g.wait_for_timeout(700);g.evaluate("go('items');sub='send';items()");g.wait_for_timeout(300);g.check('[data-k=tares]');k=len(rec());g.click('#pu');g.click('dialog[open] #yes');g.wait_for_selector('#z',timeout=30000);g.click('#z');check('Z5' in [v[2:4] for v in rec()[k:]],'a ticked setting is sent')
    g.evaluate("go('home')");g.click('[data-gr="0"]');check(g.evaluate("confRows(Cur()).every(r=>r[2]!=1)"),'after a full send nothing waits',g.evaluate('confRows(Cur()).filter(r=>r[2]==1).map(r=>r[0])'));g.fill('#cf [name=i]','127.0.0.8');g.click('#cfo');check('مستخدم' in g.inner_text('#er'),'an address belongs to one scale');g.click('#cfq');g.wait_for_selector('dialog[open] #yes');g.click('dialog[open] [data-x]');check(g.evaluate('sub')=='conf','unsaved fields ask before leaving');g.fill('#cf [name=i]','127.0.0.7');g.click('#cfo');g.wait_for_function("S.scales[0].ip=='127.0.0.7'&&document.querySelector('#cfo')?.disabled")
    check(g.evaluate("dirty(S.scales[0]).length==S.scales[0].items.length&&!S.scales[0].tested"),'a new address waits for everything');check(g.evaluate("JSON.stringify(S.scales[1])")==two,'the other scale is untouched')
    g.evaluate("async()=>{S.scales[0].ip='127.0.0.1';await save()}")
    # the owner's own picture of a scale: only a real picture, only a plain name, kept outside the items file
    J="async a=>{try{await api('photo',a);return 'ok'}catch(e){return e.message}}";check(g.evaluate(J,{'name':'../x','data':'/9j/AAAA'})!='ok' and g.evaluate(J,{'name':'m-M-520','data':'aGVsbG8='})!='ok','a bad name or file is refused')
    g.screenshot(path=D+'/p.png');g.evaluate("scalePhoto(0)");g.set_input_files('#phf',D+'/p.png');g.wait_for_selector('#phv img');g.click('#d .b.y');g.wait_for_selector('#d',state='hidden');check(len(os.listdir(D+'/data/photos'))==1 and g.evaluate("Object.keys(PH).length")==1,'photo saved')
    r=g.evaluate("async()=>{const a=S.scales[0],R=[];for(let k=0;k<6;k++){a.name='اسم '+k;R.push(save())}const o=await Promise.allSettled(R);return [o.filter(x=>x.status=='rejected').length,(await api('load')).scales[0].name,S.scales[0].name]}")
    check(r==[0,'اسم 5','اسم 5'],'quick saves in a row are all kept',r)
    # an employee can send only what is saved, whatever reaches the program
    g.keyboard.press('Escape');g.evaluate("async()=>{const i=Cur().items.find(i=>i.code==101);i.x=norm({...i.x,off:4000,tx:['نص']});await save();await api('useradd',{user:'emp',password:'test-pass-1',role:'send'});sessionStorage.clear()}")
    g.goto(u);g.fill('#us','emp');g.fill('#pw','test-pass-1');g.click('#lf button');g.wait_for_function("role=='send'&&S&&S.scales.length")
    def staff(js):
        g.wait_for_function("async()=>!(await api('progress')).busy",timeout=20000)
        return g.evaluate("async js=>{const s=S.scales[0],q={ip:s.ip,pc:S.pc,master:s.master,grp:s.grp,wide:!!s.long,items:s.items.map(i=>pay(s,i,1)),setup:null},i=q.items.find(i=>i.code==101);eval(js);try{await api('send',q);return 'sent'}catch(e){return e.message}}",js)
    check(staff('')=='sent','employee sends the saved items',staff(''))
    for js in("i.price=1","i.name='غير'","i.key=99","i.unit=true","i.off=1","i.section=7","i.lab=9","i.exp=99","i.tare=900","i.vat=4","i.cost=7","i.more='سطر'","i.raw='x'","i.texts=['غير']","i.op='B'","i.code=999","q.wide=!q.wide","q.grp='77'"):
        r=staff(js);check('مش زي المحفوظ' in r,'employee refused: '+js,r)
finally:a.kill();fk.kill();shutil.rmtree(D,ignore_errors=True)
print('ALL OK' if not bad else 'FAILED '+str(bad));sys.exit(bool(bad))
