# A pretend Dibal scale for the tests: python fake_scale.py <pc address> <scale address>...
import os,socket,sys,threading,time
PC=sys.argv[1]
def serve(ip):
    s=socket.socket();s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1);s.bind((ip,3000));s.listen(5);st={}
    dz=[('4R0021label design %d'%i).encode().ljust(60,b' ')+b'\r\n\x80'+b'0'*65 for i in range(5)]
    def back(m,k):
        time.sleep(.6);c=socket.socket();c.bind((ip,0));c.connect((PC,3001));c.settimeout(5)
        end=[(m+'PB').encode().ljust(130,b'0')];it=[v for q,v in sorted(st.items(),key=str)];d=[m.encode()+x for x in dz]
        for x in (it+end if k=='items' else d+end if k=='designs' else d+it):
            assert len(x)==130;c.sendall(x[:50]);c.sendall(x[50:]);assert c.recv(1)==b'\x06'
        c.close();print('sent back',k,flush=True)
    sold=[]
    def sell(m,id):
        time.sleep(.4);c=socket.socket();c.bind((ip,0));c.connect((PC,3001));c.settimeout(5);out=[]
        if not sold:
            sold.append(1);n=time.localtime()
            for tk,h,L,v in((1,9,[(21136,1250,3650),(21269,800,2000)],1),(2,11,[(21136,500,3650)],2),(3,16,[(21115,2000,4500)],1),(3,17,[(21115,-300,4500)],1)):
                w=lambda x:'%06d'%x[0]+('4' if x[1]<0 else '0')+'0'+'%09d'%round(abs(x[1])*x[2]/1000)+'00'+'0000'+'%06d'%abs(x[1])+'%07d'%x[2]+'000'
                r=m+'HV'+'%06d'%tk+'T'+'01'+'F'+'0'+'0'+'%09d'%0+'00000'+'%06d'%v+'00000';r=r.ljust(41,'0')+''.join(w(x) for x in L).ljust(78,'0')+'0'+time.strftime('%H%M%d%m%y',(n[0],n[1],n[2],h,5,0,0,0,0));assert len(r)==130,len(r);out.append(r.encode())
        out.append((m+'P050RES0000'+('OK' if len(out) else 'NO')).encode()+id.encode()+b'0'*109)
        for x in out:c.sendall(x);assert c.recv(1)==b'\x06'
        c.close();print('sales',len(out),flush=True)
    while 1:
        c,a=s.accept();d=b'';c.settimeout(20)
        try:
            while 1:
                x=c.recv(4096)
                if not x:break
                d+=x
        except Exception:pass
        c.close()
        if os.environ.get('FAKE_LOG'):open(os.environ['FAKE_LOG'],'ab').write(d)
        for i in range(0,len(d),130):
            r=d[i:i+130];t=r[2:4]
            if t in(b'L2',b'H2'):
                # the layout Dibal's own program uses: L2 has the price at 88, H2 at 76, a text area right before it and a blank tail
                at=88 if t==b'L2' else 76
                if r[6:7]!=b'B' and not(r[at:at+24].isdigit() and r[at+24:at+27]==b'   ' and r[at+27:at+36].isdigit() and not r[at+36:].strip()):print('BAD LAYOUT',r,flush=True);continue
                if r[6:7]==b'B':
                    for k in[k for k in st if k[0]==r[7:13]]:del st[k]
                else:st[(r[7:13],2,b'')]=r
            elif t==b'H3':st[(r[6:12],3,b'')]=r
            elif t==b'H4':st[(r[6:12],4,r[13:15])]=r
            elif t==b'PB':threading.Thread(target=back,args=(r[:2].decode(),'items' if r[6:9]==b'006' else 'designs')).start()
            elif r[2:10]==b'KB000202':threading.Thread(target=back,args=(r[:2].decode(),'full')).start()
            elif t==b'P0' and r[6:9]==b'ASK':threading.Thread(target=sell,args=(r[:2].decode(),r[15:21].decode())).start()
            elif t==b'ZH':st[(b'zz',9,b'')]=r
            if t not in(b'CW',b'L2',b'H3',b'H4'):print(ip,t,r[:60],flush=True)
for ip in sys.argv[2:]:threading.Thread(target=serve,args=(ip,)).start()
