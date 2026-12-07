# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

import struct, uuid, json, sys
class R:
    def __init__(s,d): s.d=d; s.p=0
    def take(s,n): b=s.d[s.p:s.p+n]; s.p+=n; return b
    def i32(s): return struct.unpack('<i',s.take(4))[0]
    def i64(s): return struct.unpack('<q',s.take(8))[0]
    def f32(s): return struct.unpack('<f',s.take(4))[0]
    def f64(s): return struct.unpack('<d',s.take(8))[0]
    def u8(s): return s.take(1)[0]
    def str7(s):
        n=0; sh=0
        while True:
            b=s.u8(); n|=(b&0x7f)<<sh; sh+=7
            if b<0x80: break
        return s.take(n).decode('utf-8','replace')
def val(r,t):
    if t==1: return r.u8()!=0
    if t==2: return r.u8()
    if t==3: return r.i32()
    if t==4: return r.i64()
    if t==5: return r.f32()
    if t==6: return r.f64()
    if t==7: r.take(16); return 'decimal'
    if t==8: return r.i64()
    if t==9: return str(uuid.UUID(bytes_le=r.take(16)))
    if t==10: return r.str7()
    if t==20: n=r.i32(); return {'bytes':n,'data':r.take(n)}
    if t==21: n=r.i32(); return [r.f64() for _ in range(n)]
    if t==30 or t==32: return [r.i32(),r.i32()]
    if t==31 or t==33: return [r.f32(),r.f32()]
    if t==34: return [r.i32() for _ in range(4)]
    if t==35: return [r.f32() for _ in range(4)]
    if t==36: return r.take(4).hex()
    if t==37: n=r.i32(); r.take(n); return 'bitmap'
    if t==50: return [r.f64() for _ in range(2)]
    if t==51: return [r.f64() for _ in range(3)]
    if t==52: return [r.f64() for _ in range(4)]
    if t==53: return [r.f64() for _ in range(2)]
    if t==54: return [r.f64() for _ in range(4)]
    if t==55: return [r.f64() for _ in range(6)]
    if t==56: return [r.f64() for _ in range(6)]
    if t==57 or t==72: return [r.f64() for _ in range(9)]
    if t==60: return [r.f64() for _ in range(2)]
    if t==61: return [r.f64() for _ in range(4)]
    if t==80: return [r.i32() for _ in range(3)]
    raise ValueError('type %d at %d'%(t,r.p))
def chunk(r):
    name=r.str7(); idx=r.i32()
    ni=r.i32(); nc=r.i32()
    items=[]
    for _ in range(ni):
        iname=r.str7(); iidx=r.i32(); t=r.i32()
        items.append((iname,iidx,t,val(r,t)))
    ch=[chunk(r) for _ in range(nc)]
    return {'name':name,'idx':idx,'items':items,'chunks':ch}
if __name__=='__main__':
    d=open(sys.argv[1],'rb').read()
    r=R(d); root=chunk(r); print('end',r.p,len(d))
