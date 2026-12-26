# Draws the Smooth Hataba (body poses, clothes, props) in Blender: python smooth.py <out folder> <name,name,...|all> [samples]
import bpy,sys,math,numpy as np
from mathutils import Vector
from bpy_extras.object_utils import world_to_camera_view
from skimage.measure import marching_cubes
OUT=sys.argv[1]; SPP=int(sys.argv[3]) if len(sys.argv)>3 else 40
def smin(a,b,k):
    h=np.clip(.5+.5*(b-a)/k,0,1); return b*(1-h)+a*h-k*h*(1-h)
def ell(p,c,r):
    q=(p-np.array(c))/np.array(r); k0=np.linalg.norm(q,axis=-1); k1=np.linalg.norm((p-np.array(c))/np.array(r)**2,axis=-1); return k0*(k0-1)/np.maximum(k1,1e-6)
def cap(p,a,b,ra,rb):
    a=np.array(a,float);b=np.array(b,float);t=np.clip(((p-a)@(b-a))/((b-a)@(b-a)),0,1); return np.linalg.norm(p-a-t[...,None]*(b-a),axis=-1)-(ra+(rb-ra)*t)
R=(1.27,-.22,.98)
POSES={'rest':(R,R),'wave':(R,(1.36,-.2,2.0)),'wave2':(R,(1.2,-.2,2.12)),'up':((1.34,-.15,2.05),)*2,'out':((1.36,-.3,1.55),)*2,'chin':(R,(.52,-1.08,.86)),'shy':((.66,-1.0,1.08),)*2,
 'hold':((.62,-1.0,.72),)*2,'side':(R,(1.26,-.5,1.02)),'mouth':(R,(.86,-.92,1.02)),'lift1':((1.2,-.25,2.62),)*2,'lift2':((1.3,-.25,2.28),)*2,'wipe1':(R,(1.3,-.4,1.72)),'wipe2':(R,(1.3,-.4,1.36))}
def torso(p):
    d=ell(p,(0,0,1.36),(1.0,.82,.92))
    for s in(-1,1):
        d=smin(d,np.linalg.norm(p-np.array((s*.45,.02,1.98)),axis=-1)-.47,.22); d=smin(d,cap(p,(s*.45,0,.85),(s*.5,-.02,.24),.46,.27),.16)
    return d
def body(p,pose):
    d=torso(p)
    for s,h in zip((-1,1),POSES[pose]): d=smin(d,cap(p,(s*.86,-.12,1.32),(s*h[0],h[1],h[2]),.2,.16),.06 if h[1]<-.8 else .1)
    return d
def mat(col,rough=.5,emit=0,**k):
    m=bpy.data.materials.new('m'); m.use_nodes=True; b=m.node_tree.nodes['Principled BSDF']; b.inputs['Base Color'].default_value=(*col,1); b.inputs['Roughness'].default_value=rough
    if emit: b.inputs['Emission Color'].default_value=(*col,1); b.inputs['Emission Strength'].default_value=emit
    for a,x in k.items(): b.inputs[a].default_value=x
    return m
def add(o): bpy.context.scene.collection.objects.link(o); return o
def mesh(f,lo,hi,n,m):
    ax=[np.arange(a,b,n) for a,b in zip(lo,hi)]; vol=f(np.stack(np.meshgrid(*ax,indexing='ij'),-1)); v,fc,_,_=marching_cubes(vol,0,spacing=(n,)*3); v+=np.array(lo)
    me=bpy.data.meshes.new('b'); me.from_pydata(v.tolist(),[],fc[:,::-1].tolist()); me.update(); vn=np.zeros(len(v)*3); me.vertices.foreach_get('normal',vn)
    if vn.reshape(-1,3)[np.argmax(v[:,2]),2]<0: me.flip_normals()
    me.polygons.foreach_set('use_smooth',[True]*len(me.polygons)); me.materials.append(m); return add(bpy.data.objects.new('b',me)),v
def sph(c,r,m,rot=(0,0,0)):
    r=(r,)*3 if np.isscalar(r) else r
    bpy.ops.mesh.primitive_uv_sphere_add(segments=40,ring_count=20,location=c,rotation=rot); o=bpy.context.object; o.scale=r; bpy.ops.object.shade_smooth(); o.data.materials.append(m); return o
def tube(pts,r,m,cyc=False,ext=0,order=4):
    c=bpy.data.curves.new('t','CURVE'); c.dimensions='3D'; c.bevel_depth=r; c.bevel_resolution=6; c.extrude=ext; c.use_fill_caps=True; s=c.splines.new('NURBS'); s.points.add(len(pts)-1)
    for q,p in zip(s.points,pts): q.co=(*p,1)
    s.use_cyclic_u=cyc; s.use_endpoint_u=not cyc; s.order_u=min(order,len(pts)); s.resolution_u=8; c.materials.append(m); return add(bpy.data.objects.new('t',c))
def bev(o,w=.03):
    b=o.modifiers.new('b','BEVEL'); b.width=w; b.segments=4; b.limit_method='ANGLE'; bpy.ops.object.shade_smooth(); return o
def cyl(c,r,h,m,rot=(0,0,0),r2=None,w=.02):
    bpy.ops.mesh.primitive_cone_add(vertices=48,radius1=r,radius2=r if r2 is None else r2,depth=h,location=c,rotation=rot); o=bpy.context.object; o.data.materials.append(m); return bev(o,w)
def box(c,s,m,rot=(0,0,0),w=.03):
    bpy.ops.mesh.primitive_cube_add(size=1,location=c,rotation=rot); o=bpy.context.object; o.scale=s; bpy.ops.object.transform_apply(location=False,rotation=False); o.data.materials.append(m); return bev(o,w)
def ring(z,off,r,m,n=60,a0=0,a1=2*math.pi,ext=0):
    c=a1-a0>6.2; return tube([ray(t,z,off) for t in np.linspace(a0,a1,n,endpoint=not c)],r,m,c,ext)
def ray(ang,z,off):
    d=np.array((math.sin(ang),-math.cos(ang),0)); p=np.array((0,0,z))+np.linspace(0,1.6,800)[:,None]*d; return p[np.where(torso(p)<off)[0][-1]]
def surf(x,z,off=0):
    p=np.c_[np.full(3000,x),np.linspace(-1.5,0,3000),np.full(3000,z)]; return p[np.where(torso(p)<off)[0][0]]
F=(math.pi/2,0,0)   # a disc that faces us
def scene():
    bpy.ops.wm.read_factory_settings(use_empty=True); sc=bpy.context.scene
    def light(loc,e,size,c):
        l=bpy.data.lights.new('l','AREA'); l.energy=e; l.size=size; l.color=c; o=add(bpy.data.objects.new('l',l)); o.location=loc; o.rotation_euler=(Vector((0,0,1.2))-Vector(loc)).to_track_quat('-Z','Y').to_euler()
    light((-3.2,-4,4.8),205,2.6,(1,.95,.88)); light((4,-3,2.2),75,4,(1,.92,.88)); light((2.2,3.5,4),150,2,(1,.93,.84))
    w=bpy.data.worlds.new('w'); sc.world=w; w.use_nodes=True; b=w.node_tree.nodes['Background']; b.inputs[0].default_value=(1,.96,.92,1); b.inputs[1].default_value=.42
    cam=bpy.data.cameras.new('c'); cam.type='ORTHO'; cam.ortho_scale=3.49; co=add(bpy.data.objects.new('c',cam)); t=Vector((0,0,1.625)); co.location=t+Vector((0,-10*math.cos(.08),10*math.sin(.08))); co.rotation_euler=(t-co.location).to_track_quat('-Z','Y').to_euler(); sc.camera=co
    sc.render.engine='CYCLES'; cy=sc.cycles; cy.samples=SPP; cy.use_denoising=True; cy.max_bounces=5; sc.render.film_transparent=True; sc.render.resolution_x=384; sc.render.resolution_y=432; sc.view_settings.view_transform='Standard'; sc.view_settings.exposure=.14
    sc.render.image_settings.file_format='PNG'; sc.render.image_settings.color_mode='RGBA'; return sc
C={'red':(.72,.05,.07),'white':(.93,.90,.84),'navy':(.05,.10,.36),'blue':(.07,.20,.62),'yellow':(1,.66,.08),'teal':(.05,.42,.36),'dark':(.03,.028,.035),'brown':(.27,.12,.05),'tan':(.62,.36,.14),'green':(.10,.42,.14),'orange':(1,.28,.03),'purple':(.28,.10,.55),'sky':(.18,.62,.82),'cream':(.93,.84,.66),'band':(.035,.16,.075),'grey':(.42,.44,.47)}
def M(n,rough=.55,**k): return mat(C[n],rough,**k)
def gold(): return mat((.86,.52,.13),.24,Metallic=1.0)
def dome(m,rz=.66,z=2.04,rx=1.0,ry=.87): return mesh(lambda p:np.maximum(ell(p,(0,0,z),(rx,ry,rz)),z-p[...,2]),(-1.2,-1.1,z-.1),(1.2,1.1,z+rz+.1),.03,m)[0]
def brim(m,r=.1,z=2.07,rx=.98,ry=.86): return tube([(rx*math.sin(a),-ry*math.cos(a),z) for a in np.linspace(0,2*math.pi,48,endpoint=False)],r,m,True)
def sock(m,s=1):
    P=[((0,0,2.35),.62),((.25*s,0,2.75),.42),((.62*s,-.1,2.93),.27),((.98*s,-.2,2.86),.17),((1.18*s,-.28,2.62),.1)]
    def f(p):
        d=np.maximum(ell(p,(0,0,2.04),(1.0,.87,.66)),2.04-p[...,2])
        for (a,ra),(b,rb) in zip(P,P[1:]): d=smin(d,cap(p,a,b,ra,rb),.08)
        return np.maximum(d,2.04-p[...,2])
    mesh(f,(-1.3,-1.1,1.95),(1.5,1.1,3.35),.03,m)
def mug(c,s=1):
    x,y,z=c; w=mat((.90,.92,.95),.3); cyl((x,y,z),.2*s,.4*s,w); cyl((x,y,z+.195*s),.165*s,.03,M('brown',.3)); tube([(x+.17*s,y,z+.12*s),(x+.36*s,y,z+.13*s),(x+.36*s,y,z-.12*s),(x+.17*s,y,z-.12*s)],.035*s,w)
    box((x,y-.2*s,z),(.02,.02,.02),w)
def steam(k):
    for i,x in enumerate((1.2,1.36)): tube([(x+k*.05*math.sin(q*1.6+i),-.55,1.36+q*.1) for q in range(6)],.025,mat((.62,.66,.70),.9))
def zed(x,z,s):
    m=M('band'); q=lambda a,b:tube([a,(np.array(a)+b)/2,b],.03,m,order=2)
    q((x,-.3,z+s),np.array((x+s,-.3,z+s))); q((x+s,-.3,z+s),np.array((x,-.3,z))); q((x,-.3,z),np.array((x+s,-.3,z)))
def note(x,z,two=False):
    m=mat((.10,.10,.16),.3); sph((x,-.3,z),(.095,.05,.07),m,(0,-.4,0)); tube([(x+.08,-.3,z),(x+.08,-.3,z+.2),(x+.08,-.3,z+.4)],.022,m,order=2)
    if two: sph((x+.27,-.3,z+.05),(.095,.05,.07),m,(0,-.4,0)); tube([(x+.35,-.3,z+.05),(x+.35,-.3,z+.25),(x+.35,-.3,z+.45)],.022,m,order=2); tube([(x+.08,-.3,z+.4),(x+.2,-.3,z+.425),(x+.35,-.3,z+.45)],.04,m,order=2)
    else: tube([(x+.08,-.3,z+.4),(x+.17,-.3,z+.33),(x+.2,-.3,z+.22)],.03,m)
def ball(z):
    sph((0,-.25,z),.23,M('red',.3)); w=M('white',.3)
    for a in(-.55,.55): sph((a*.2,-.42,z+.05*a),(.07,.09,.07),w)
def brush(dz):
    tube([(.02,-1.13,1.13+dz),(.6,-1.14,1.09+dz),(1.3,-1.1,1.0+dz)],.045,M('blue',.3)); box((.07,-1.13,1.2+dz),(.28,.09,.12),mat((.75,.90,1),.6),w=.02)
def book(k):
    b=M('blue'); pg=M('cream',.8); ln=M('grey',.8)
    for s in(-1,1):
        rot=(.35,0,-s*.12); box((s*.33,-1.12,.66),(.66,.05,.5),b,rot); box((s*.32,-1.16,.68),(.60,.04,.44),pg,rot)
        for i in range(3): box((s*.32,-1.21+i*.0,.80-i*.11),(.40 if (i+k+(s>0))%3 else .26,.02,.025),ln,rot,.004)
    if k: box((.12,-1.22,.72),(.24,.015,.42),pg,(.35,0,.9),.004)
def dumb(z):
    d=M('dark',.35); tube([(-1.2,-.42,z),(0,-.42,z),(1.2,-.42,z)],.045,M('grey',.25,Metallic=1.0),order=2)
    for s in(-1,1): cyl((s*1.1,-.42,z),.27,.12,d,(0,math.pi/2,0)); cyl((s*1.26,-.42,z),.2,.12,d,(0,math.pi/2,0))
def cloth(z): mesh(lambda p:np.maximum(np.abs(p[...,1]+.62+.03*np.sin(p[...,0]*13)+.03*np.sin(p[...,2]*11))-.035,np.maximum(np.abs(p[...,0]-1.2)-.27,np.abs(p[...,2]-z)-.25+.03*np.sin(p[...,0]*16))),(.8,-.85,z-.4),(1.55,-.4,z+.4),.02,M('teal',.8))
def flame(x,z,s):
    for k,c in((1,'red'),(.72,'orange'),(.42,'yellow')):
        y=-.1-(1-k)*.35; mesh(lambda p:smin(np.linalg.norm(p-np.array((x,y,z)),axis=-1)-.17*s*k,cap(p,(x,y,z),(x+.03,y,z+.5*s*k),.15*s*k,.02),.05),(x-.35*s,y-.3*s,z-.3*s),(x+.35*s,y+.3*s,z+.7*s),.025*s,mat(C[c],.6,emit=.5))
def lay_sunglasses():
    d=mat((.02,.02,.03),.12)
    for s in(-1,1): p=surf(s*.29,1.37); sph(p+np.array((0,-.03,0)),(.215,.06,.175),d,(0,0,s*.22)); h=surf(s*.29-.07,1.43); sph(h+np.array((0,-.1,0)),(.05,.01,.025),mat((1,1,1),.4,emit=.8),(0,-.4,0)); tube([surf(s*.48,1.41,.03),surf(s*.7,1.42,.03),surf(s*.9,1.43,.03)],.025,d)
    tube([surf(-.12,1.41,.05),surf(0,1.43,.06),surf(.12,1.41,.05)],.028,d)
def lay_beanie(): dome(M('red',.85),.72); brim(M('white',.9),.12); sph((0,0,2.86),.17,M('white',.95)); [tube([(.99*math.sin(a)*math.cos(b),-.88*math.cos(a)*math.cos(b),2.05+.72*math.sin(b)) for b in np.linspace(.1,1.45,9)],.022,mat((.5,.02,.04),.9)) for a in np.linspace(-1.5,1.5,9)]
def lay_santa(): sock(M('red',.85)); brim(M('white',.95),.12); sph((1.2,-.3,2.52),.15,M('white',.95))
def lay_nightcap():
    sock(M('navy',.85),1); brim(M('cream',.9),.1); sph((1.2,-.3,2.52),.14,M('yellow',.8))
    for x,z in((-.55,2.32),(-.1,2.42),(.4,2.36),(-.25,2.66),(.22,2.78)): sph((x,-.87*math.sqrt(max(.02,1-(x/1.0)**2-((z-2.04)/.8)**2))-.04,z),(.055,.02,.055),M('yellow',.6))
def lay_party():
    for i,c in enumerate(('red','yellow','red','yellow')): cyl((0,-.05,2.36+i*.2+.1),.44*(1-i*.23),.205,M(c),r2=.44*(1-(i+1)*.23),w=.005)
    sph((0,-.05,3.16),.11,M('sky',.7)); m=M('blue'); [sph(q,.045,M(c)) for q,c in(((-1.2,0,2.7),'red'),((-1.0,0,3.0),'blue'),((1.15,0,2.85),'yellow'),((1.3,0,2.5),'green'))]
def lay_scrubs(): dome(M('teal',.85),.6); brim(M('teal',.85),.07); [sph((x,-.88*math.sqrt(max(.02,1-x*x-((z-2.04)/.62)**2))-.01,z),(.05,.02,.05),M('green',.7)) for x,z in((-.6,2.25),(-.2,2.45),(.25,2.28),(.6,2.38),(.05,2.6))]
def lay_cap(): dome(M('blue',.8),.62); mesh(lambda p:np.maximum(ell(p,(.25,-.75,2.12),(.78,.62,.09)),p[...,1]+.6),(-.7,-1.5,1.95),(1.2,-.5,2.3),.025,M('navy',.7)); sph((0,0,2.67),.06,M('navy')); sph((0,-.80,2.36),(.13,.03,.11),M('white'))
def lay_umbrella():
    for i in range(8):
        a=i*math.pi/4; mesh(lambda p:np.maximum.reduce([np.abs(ell(p,(0,0,2.62),(1.46,1.2,.66)))-.02,2.66-p[...,2]+.07*np.cos(4*np.arctan2(p[...,1],p[...,0])*1.0)**2*0,-(math.cos(a)*p[...,1]-math.sin(a)*p[...,0]),(math.cos(a+math.pi/4)*p[...,1]-math.sin(a+math.pi/4)*p[...,0])]),(-1.6,-1.4,2.5),(1.6,1.4,3.4),.035,M('blue' if i%2 else 'sky',.7))
    tube([(1.26,-.66,.8),(1.05,-.5,1.8),(.86,-.3,2.75)],.035,M('brown'),order=2); 
    for x,z in((-1.38,2.3),(-1.25,1.8),(1.42,2.35)): sph((x,-.3,z),(.035,.035,.075),mat((.2,.6,.95),.2))
def lay_fanoos():
    x,y,z=1.28,-.72,.72; g=gold(); cyl((x,y,z-.27),.17,.09,g); mesh(lambda p:ell(p,(x,y,z),(.17,.17,.23)),(x-.3,y-.3,z-.3),(x+.3,y+.3,z+.3),.02,mat((1,.55,.10),.3,emit=1.1)); cyl((x,y,z+.27),.18,.16,g,r2=.03)
    for a in range(6): t=a*math.pi/3+.2; tube([(x+.17*math.sin(t)*math.sqrt(1-(q/.26)**2),y-.17*math.cos(t)*math.sqrt(1-(q/.26)**2),z+q) for q in np.linspace(-.22,.22,7)],.014,g)
    tube([(x+.07*math.sin(a),y,z+.42+.07*math.cos(a)) for a in np.linspace(0,2*math.pi,12,endpoint=False)],.014,g,True)
def lay_taqiya(): dome(M('white',.9),.55,rx=.98,ry=.85); tube([(.985*math.sin(a),-.855*math.cos(a),2.08) for a in np.linspace(0,2*math.pi,48,endpoint=False)],.045,M('cream',.9),True); [sph((x,-.86*math.sqrt(1-x*x*1.03),2.2),(.03,.02,.03),gold()) for x in np.linspace(-.85,.85,9)]
def lay_crescent(): m=mat(C['yellow'],.4,emit=.45); mesh(lambda p:np.maximum(ell(p,(1.17,0,2.98),(.29,.1,.29)),-ell(p,(1.29,0,3.04),(.23,.4,.23))),(.8,-.2,2.6),(1.55,.2,3.35),.015,m)
def lay_crown():
    g=gold(); n=7; N=lambda p:np.arctan2(p[...,0],-p[...,1])
    mesh(lambda p:np.maximum(np.abs(np.hypot(p[...,0],p[...,1])-.56-.12*(p[...,2]-2.3))-.035,np.maximum(2.28-p[...,2],p[...,2]-2.55-.32*np.abs(((N(p)/(2*math.pi)*n)%1)*2-1))),(-.75,-.75,2.2),(.75,.75,3.0),.02,g)
    for i in range(n): a=(i)*2*math.pi/n; sph((.64*math.sin(a),-.64*math.cos(a),2.9),.055,g); 
    for i,c in((-1,'blue'),(0,'red'),(1,'green')): sph((.6*math.sin(i*.6),-.6*math.cos(i*.6)-.03,2.44),(.06,.03,.06),M(c,.12))
def lay_scarf():
    r=M('red',.9); w=M('white',.9); n=20
    for i in range(n): ring(.84,-.03,.19,r if i%2 else w,7,i*2*math.pi/n,(i+1)*2*math.pi/n+.02)
    p=ray(.42,.80,.14)
    for i in range(4): box((p[0]+.03*i,p[1]-.06,.66-i*.13),(.26,.09,.135),r if i%2==0 else w,(0,-.12,0))
def lay_balloons():
    for (x,z),c in(((-1.24,2.98),'red'),((-.86,3.1),'yellow'),((-1.28,2.5),'blue')): sph((x,-.1,z),(.22,.22,.25),M(c,.18)); tube([(x,-.1,z-.25),(x*.95-.12,-.2,1.9),(-1.3,-.38,1.02)],.011,M('grey'))
def lay_kahk(): cyl((0,-1.16,.72),.25,.12,M('tan',.8),F,w=.04); [sph((.13*math.sin(a),-1.23,.72+.13*math.cos(a)),(.035,.02,.035),M('white')) for a in np.linspace(0,6.28,7)[:-1]]; sph((0,-1.23,.72),(.035,.02,.035),M('white'))
def lay_sheep():
    w=M('white',.95); d=M('dark',.6); x,y,z=1.08,-1.0,.36
    for i in range(26): a=i*2.4; r=.17*math.sqrt(i/26); sph((x+r*1.35*math.cos(a),y+.04*math.sin(i),z+r*math.sin(a)),.095,w)
    sph((x+.32,y-.08,z+.04),(.1,.09,.12),d); [sph((x+.32+s*.1,y-.08,z+.1),(.05,.03,.03),d) for s in(-1,1)]; [sph((x+.32+s*.04,y-.16,z+.07),.02,w) for s in(-1,1)]; [cyl((x+q,y,z-.24),.03,.16,d) for q in(-.14,-.04,.08,.17)]
def lay_book1(): book(0)
def lay_book2(): book(1)
def lay_cup(): mug((1.24,-.68,1.06))
def lay_steam1(): steam(1)
def lay_steam2(): steam(-1)
def lay_sip(): mug((.2,-1.12,1.0),1.05)
def lay_thermo(): tube([(.02,-.95,1.15),(.3,-1.05,1.19),(.62,-1.1,1.24)],.035,mat((.85,.92,.95),.15)); tube([(.02,-.97,1.15),(.16,-1.03,1.17),(.3,-1.09,1.19)],.03,M('red'))
def lay_z1(): zed(1.0,2.62,.2)
def lay_z2(): zed(.98,2.5,.17); zed(1.2,2.86,.25)
def lay_notes1(): note(-1.4,2.2); note(1.0,2.6,True)
def lay_notes2(): note(-1.3,2.45,True); note(1.15,2.5)
def lay_phones():
    d=M('dark',.35); r=M('red',.35); tube([(1.03*math.sin(a),-.05,1.62+1.0*math.cos(a)) for a in np.linspace(-1.5,1.5,15)],.06,d)
    for s in(-1,1): cyl((s*1.04,-.08,1.56),.25,.16,r,(0,math.pi/2,0),w=.05); cyl((s*1.13,-.08,1.56),.14,.06,d,(0,math.pi/2,0))
def lay_ball1(): ball(3.1)
def lay_ball2(): ball(2.52)
def lay_brush1(): brush(.03)
def lay_brush2(): brush(-.05)
def lay_foam(): [sph(surf(x,z,.02),r,mat((.90,.96,1),.4)) for x,z,r in((-.1,1.10,.05),(-.03,1.06,.06),(.06,1.05,.05),(.13,1.09,.04),(-.13,1.15,.03))]
def lay_sandwich():
    for z,c,s in((.98,'tan',(.62,.3,.12)),(.895,'green',(.68,.34,.05)),(.86,'red',(.6,.32,.04)),(.78,'tan',(.62,.3,.12))): box((0,-1.12,z),s,M(c,.8),w=.05)
def lay_dumb1(): dumb(2.86)
def lay_dumb2(): dumb(2.5)
def lay_film():
    x,z=1.0,1.2; r=(0,0,-.12); box((x,-1.16,z),(.74,.05,.62),M('dark',.25),r,.05); t=mat((.62,.66,.70),.6,emit=.15); y=-1.21
    mesh(lambda p:np.maximum(smin(ell(p,(x,y,z+.07),(.17,.05,.13)),smin(cap(p,(x-.08,y,z),(x-.1,y,z-.2),.07,.03),cap(p,(x+.08,y,z),(x+.1,y,z-.2),.07,.03),.03),.05),np.abs(p[...,1]-y)-.03),(x-.3,y-.1,z-.35),(x+.3,y+.1,z+.3),.012,t)
def lay_flames(): flame(-1.3,2.0,.8); flame(1.3,2.0,.8); flame(-.35,2.62,.85); flame(.35,2.66,.9); flame(0,2.5,.9)
def lay_cloth1(): cloth(1.8)
def lay_cloth2(): cloth(1.42)
def lay_heart(): s=.26; mesh(lambda p:(lambda x,y,z:(x*x+2.25*y*y+z*z-1)**3-x*x*z**3-.1125*y*y*z**3)((p[...,0]-1.12)/s,(p[...,1]+.2)/s,(p[...,2]-2.72)/s),(.75,-.5,2.35),(1.5,.1,3.1),.018,mat((.85,.06,.12),.25))
def make_body(pose):
    bp=lambda p:body(p,pose); o,v=mesh(bp,(-1.65,-1.45,-.1),(1.65,1.0,2.95),.035,mat((1,1,1),.62)); me=o.data; x,y,z=v.T
    arm=np.minimum.reduce([cap(v,(s*.86,-.12,1.32),(s*h[0],h[1],h[2]),.2,.16) for s,h in zip((-1,1),POSES[pose])])<.03
    front=(y<-.25)&~arm; e=np.sqrt((x/.68)**2+((z-1.3)/.42)**2); col=np.tile((.97,.945,.88),(len(v),1)); fm=np.where(front,np.clip((1.25-e)/.5,0,1),0)[:,None]*.6; col=col*(1-fm)+np.array((.99,.90,.79))*fm
    ch=(sum(np.exp(-(((x-s*.47)/.125)**2+((z-1.17)/.085)**2)**1.3) for s in(-1,1))*np.where(front,.8,0))[:,None]; col=col*(1-ch)+np.array((.95,.34,.32))*ch
    ca=me.color_attributes.new('c','FLOAT_COLOR','POINT'); ca.data.foreach_set('color',np.c_[col,np.ones(len(v))].ravel().astype('f')); nt=me.materials[0].node_tree; at=nt.nodes.new('ShaderNodeAttribute'); at.attribute_name='c'; b=nt.nodes['Principled BSDF']; nt.links.new(at.outputs['Color'],b.inputs['Base Color']); b.inputs['Subsurface Weight'].default_value=.12; b.inputs['Subsurface Scale'].default_value=.08
    Z=1.86; g=gold(); gl=mat((.18,.62,.82),.06); wh=mat((1,1,1),.3,emit=1); ring(Z,.02,.022,mat(C['band'],.8),ext=.055)
    for s in(-1,1):
        p=ray(s*.36,Z,.04); d=Vector((math.sin(s*.36)*.55,-1,.22)).normalized(); q=d.to_track_quat('Z','Y').to_euler()
        for r,dep,o_,m in((.185,.13,.05,g),(.215,.05,.125,g),(.165,.02,.147,gl)): cyl(Vector(p)+d*o_,r,dep,m,q,w=.018)
        rt=d.cross(Vector((0,0,1))).normalized(); sph(Vector(p)+d*.162-rt*.055+rt.cross(d)*.06,(.035,.01,.025),wh,q)
    p0,p1=(Vector(ray(a,Z,.11)) for a in(-.36,.36)); tube([p0,(p0+p1)/2+Vector((0,-.06,.02)),p1],.03,g)
LAY=[k[4:] for k in globals() if k.startswith('lay_')]
names=[('body_'+p) for p in POSES]+LAY if sys.argv[2]=='all' else sys.argv[2].split(',')
for n in names:
    sc=scene()
    if n.startswith('body_'): make_body(n[5:])
    else:
        globals()['lay_'+n](); pose={'fanoos':'side','cup':'side','umbrella':'side'}.get(n,'rest')
        f=(lambda p:body(p,pose)) if n not in('scarf','phones') else torso
        h,_=mesh(f,(-1.65,-1.45,-.1),(1.65,1.0,2.95),.045,mat((1,1,1))); h.is_holdout=True
    sc.render.filepath=f'{OUT}/{n}.png'; bpy.ops.render.render(write_still=True)
if 'body_rest' in names:
    bpy.context.view_layer.update()
    for k,(x,z) in {'eye':(.27,1.36),'mouth':(0,1.165),'cheek':(.47,1.17),'brow':(.27,1.53)}.items():
        q=world_to_camera_view(sc,sc.camera,Vector(surf(x,z))); print('AT',k,round(q.x*32,2),round((1-q.y)*36,2))
