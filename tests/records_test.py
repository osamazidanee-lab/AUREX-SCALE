# Quick test on Linux: items written in the official layout are put on a pretend scale, pulled, sent back, and must be identical.
# Then the sales reports. Needs tools/build_linux.sh first, mono, and playwright with chromium. All goods here are made up.
import subprocess,os,shutil,socket,tempfile,time,sys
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
    def send(js):
        n=len(rec());g.wait_for_timeout(600);g.evaluate('void '+js);g.wait_for_timeout(300);g.click('#yes');g.wait_for_selector('#z',timeout=30000);g.click('#z');return rec()[n:]
    g.goto(u);g.fill('#pw','abcdef9');g.fill('#pw2','abcdef9');g.click('#lf button');g.wait_for_selector('#add1')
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
    g.click('[data-t=sales]');g.click('#gs');g.click('#yes');g.wait_for_selector('#z',timeout=45000);g.click('#z');g.wait_for_selector('#sz')
    g.click('[data-y=ticket]');g.wait_for_timeout(400);check(g.locator('.fx tbody tr').count()==4,'sales by ticket')
    g.click('#sv');check(g.locator('#svr tbody tr').count()==1,'returned line');g.keyboard.press('Escape');g.wait_for_timeout(300)
    g.click('#sz');check('تقرير نهاية اليوم' in g.inner_text('.zr'),'end of day report')
finally:a.kill();fk.kill();shutil.rmtree(D,ignore_errors=True)
print('ALL OK' if not bad else 'FAILED '+str(bad));sys.exit(bool(bad))
