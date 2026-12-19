# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

import json, sys
nodes=[]; wires=[]; n=[0]
PART=["Profile","Material","Class","Name","Part Prefix","Assembly Prefix","Finish","Position Plane","Plane Offset","Rotation","Rotation Offset","Position Depth","Depth Offset"]
PORTS={
 "tekla.model.beam":["Start","End"]+PART+["Run"],
 "tekla.model.column":["Base","Height"]+PART+["Run"],
 "tekla.model.contourplate":["Outline","Chamfer","Profile","Material","Class","Name","Part Prefix","Assembly Prefix","Finish","Position Depth","Depth Offset","Run"],
 "tekla.model.setuda":["Object","Name","Value","Run"],
 "std.struct.stairtower":["Origin","Rotation","Height","Flights","Flight Width","Flight Gap","Landing Depth","Target Rise","Step Rule","Tread Thickness","Handrail Height","Stair Handrail Height","Post Spacing","Brace Every"],
 "core.input.textbox":["Data"],
}
OUT={"Column Base":0,"Column Height":1,"Beam Start":2,"Beam End":3,"Stringer Start":4,"Stringer End":5,"Tread Outline":6,"Tread Profile":7,
     "Brace Start":8,"Brace End":9,"Handrail Start":10,"Handrail End":11,"Knee Rail Start":12,"Knee Rail End":13,"Post Base":14,"Post Height":15,"Landing Outline":16,"Report":17}
def nid():
    n[0]+=1; return "00000000-0000-0000-0007-%012d"%n[0]
def add(t,x,y,label=None,state=None,data=None,extra=None):
    i=nid(); o={"id":i,"type":t,"x":x,"y":y}
    if label: o["label"]=label
    if state: o["state"]=state
    if data:
        names=PORTS[t]; ins=[{"name":nm} for nm in names]
        for k,v in data.items():
            tag="num" if isinstance(v,float) else "int" if isinstance(v,int) else "str"
            ins[names.index(k)]["data"]={"{0}":[{"t":tag,"v":str(v)}]}
        o["inputs"]=ins
    if extra: o.update(extra)
    nodes.append(o); return i
def w(a,ao,b,bt,bi):
    if isinstance(bi,str): bi=PORTS[bt].index(bi)
    wires.append({"from":a,"output":ao,"to":b,"input":bi})
types={}
def slider(label,mn,mx,val,y,dec=0):
    return add("core.input.slider",0,y,label,{"min":str(mn),"max":str(mx),"decimals":str(dec),"value":str(val)})
def text(label,val,x,y):
    return add("core.input.textbox",x,y,label,{"text":val,"multiline":"0"})

Y=0; S={}
for key,label,mn,mx,val in [("Height","Hoehe oberstes Podest [mm]",2000,30000,9000),("Flights","Anzahl Laeufe",2,20,6),
    ("Flight Width","Laufbreite [mm]",600,1600,1000),("Flight Gap","Treppenauge [mm]",0,1000,200),("Landing Depth","Podesttiefe [mm]",800,2500,1200),
    ("Target Rise","Ziel-Steigung [mm]",150,220,190),("Rotation","Drehung [Grad]",0,360,0),("Post Spacing","Pfostenabstand max. [mm]",800,2000,1500)]:
    S[key]=slider(label,mn,mx,val,Y); Y+=150
LAY=add("std.struct.stairtower",420,300,"Treppenturm Geometrie",data={"Step Rule":630.0,"Tread Thickness":30.0,"Handrail Height":1100.0,"Stair Handrail Height":1000.0,"Brace Every":1})
types[LAY]="std.struct.stairtower"
for k,s in S.items(): w(s,0,LAY,"std.struct.stairtower",k)
REP=add("core.input.textbox",420,1250,"Kontrolle Steigung / Auftritt")
w(LAY,OUT["Report"],REP,"core.input.textbox",0)

TX=820; ty=0
MAT1=text("Material tragend","S355J2",TX,ty); ty+=110
MAT2=text("Material Gelaender / Roste","S235JR",TX,ty); ty+=110
FIN=text("Oberflaeche","FEUERVERZINKT",TX,ty); ty+=110
RUN=add("core.input.toggle",TX,ty,"In Tekla erzeugen",{"value":"0"}); ty+=110
UDAN=text("UDA-Name Ausfuehrungsklasse","USER_FIELD_1",TX,ty); ty+=110
UDAV=text("Wert Ausfuehrungsklasse","EN 1090-2 EXC2",TX,ty); ty+=150

BX=1300; by=0; bakes=[]
def bake(t,label,inputs,profile,mat,cls,name,pos=None):
    global by,ty
    d={"Class":cls,"Name":name}
    if pos: d.update(pos)
    i=add(t,BX,by,label,data=d); types[i]=t
    prof=text("Profil "+label,profile,TX,ty) if profile else None
    if prof: ty+=110; w(prof,0,i,t,"Profile")
    for port,out in inputs: w(LAY,OUT[out],i,t,port)
    w(mat,0,i,t,"Material"); w(FIN,0,i,t,"Finish"); w(RUN,0,i,t,"Run")
    bakes.append(i); by+=430; return i
HB={"Rotation":"FRONT","Position Depth":"BEHIND"}
bake("tekla.model.column","Stuetzen",[("Base","Column Base"),("Height","Column Height")],"HEA200",MAT1,"4","STUETZE")
bake("tekla.model.beam","Podesttraeger",[("Start","Beam Start"),("End","Beam End")],"UPE200",MAT1,"3","PODESTTRAEGER",HB)
bake("tekla.model.beam","Treppenwangen",[("Start","Stringer Start"),("End","Stringer End")],"UPE200",MAT1,"6","TREPPENWANGE",HB)
bake("tekla.model.beam","Verbaende",[("Start","Brace Start"),("End","Brace End")],"L70*7",MAT1,"8","VERBAND")
st=bake("tekla.model.contourplate","Stufen",[("Outline","Tread Outline"),("Profile","Tread Profile")],None,MAT2,"10","STUFE",{"Position Depth":"BEHIND"})
bake("tekla.model.contourplate","Podestbelag",[("Outline","Landing Outline"),("Profile","Tread Profile")],None,MAT2,"11","GITTERROST",{"Position Depth":"BEHIND"})
bake("tekla.model.beam","Handlauf",[("Start","Handrail Start"),("End","Handrail End")],"RO42.4*3.2",MAT2,"12","HANDLAUF")
bake("tekla.model.beam","Knieleiste",[("Start","Knee Rail Start"),("End","Knee Rail End")],"RO33.7*3.2",MAT2,"12","KNIELEISTE")
bake("tekla.model.column","Pfosten",[("Base","Post Base"),("Height","Post Height")],"RO42.4*3.2",MAT2,"12","PFOSTEN")

COMB=add("std.tree.combine",1800,1600,"Alle Teile",extra={"inputCount":len(bakes)})
for k,b in enumerate(bakes): wires.append({"from":b,"output":0,"to":COMB,"input":k})
UDA=add("tekla.model.setuda",2150,1600,"Ausfuehrungsklasse setzen"); types[UDA]="tekla.model.setuda"
wires.append({"from":COMB,"output":0,"to":UDA,"input":0})
w(UDAN,0,UDA,"tekla.model.setuda","Name"); w(UDAV,0,UDA,"tekla.model.setuda","Value"); w(RUN,0,UDA,"tekla.model.setuda","Run")

g={"format":"parametrus-graph","version":1,"meta":{"description":
 "Vorlage: freistehender Industrie-Treppenturm (zweilaeufig gegenlaeufig, Podeste an beiden Enden). "
 "Geometrie ueber Slider, Profile/Material als Text. 'In Tekla erzeugen' einschalten, um die Teile anzulegen; "
 "Ausfuehrungsklasse EXC2 wird als UDA (Name/Wert anpassbar) auf alle Teile geschrieben. "
 "Nur Geometrie: ersetzt weder Statik noch Normpruefung (EN 1090-2, EN ISO 14122-3); Anschluesse, Schweissnaehte und Fussplatten sind nicht enthalten."},
 "nodes":nodes,"wires":wires}
json.dump(g,open(sys.argv[1],"w"),indent=1,ensure_ascii=False)
print(len(nodes),"nodes",len(wires),"wires")
