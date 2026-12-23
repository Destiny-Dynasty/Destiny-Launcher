"""Bake one sixth-turn of a six-sided cut emerald. Run with Python, numpy and Pillow."""
from pathlib import Path
import math
import numpy as np
from PIL import Image

# One sixth-turn closes the loop by symmetry. 24 x 30 logical pixels at 3x.
WIDTH, HEIGHT, COUNT = 72, 90, 60
AA = 4
Y, X = np.mgrid[:HEIGHT*AA, :WIDTH*AA]
X = (X + .5)/(AA*3) - 12
Y = 15 - (Y + .5)/(AA*3)


def unit(v):
    return v / np.linalg.norm(v)


def render(phase):
    angle = (phase + .15)*math.pi/3
    out = np.zeros((*X.shape, 4), dtype=np.float64)
    zbuf = np.full_like(X, -100.)
    light = unit(np.array([-.62, .76, .62]))
    spec = unit(np.array([-.37, .52, 1.]))
    rim = unit(np.array([.6, -.4, 1.]))
    def ring(radius, y, offset=0):
        t = angle + offset + np.arange(7)*math.pi/3
        return np.array([radius*np.sin(t), np.full(7, y), radius*np.cos(t)]).T

    def facet(a,b,c,contrast):
        x,y,z = a
        u,v = b-a,c-a
        area = u[0]*v[1]-u[1]*v[0]
        if abs(area) < 1e-7:
            return
        normal = unit(np.cross(u,v))
        if normal.dot((a+b+c)/3)<0:
            normal = -normal
        if normal[2] <= 0:
            return
        s = ((X-x)*v[1]-(Y-y)*v[0])/area
        t = ((Y-y)*u[0]-(X-x)*u[1])/area
        depth = z+s*u[2]+t*v[2]
        mask = (s>=0)&(t>=0)&(s+t<=1)&(depth>zbuf)
        zbuf[mask]=depth[mask]
        diffuse = normal.dot(light)
        intensity = np.clip(.53+.38*diffuse+contrast+.09*Y[mask]/14,0,1)
        dark = np.array([0,47,53])
        mid = np.array([0,218,131])
        bright = np.array([160,255,207])
        k = intensity[:,None]
        color = dark+(mid-dark)*np.minimum(1,k*1.75)+(bright-mid)*np.maximum(0,(k-.57)/.43)
        shine = .90*max(0,normal.dot(spec))**48+.6*max(0,normal.dot(rim))**60
        edge = np.minimum(np.minimum(s,t),1-s-t)[mask]
        color += (255-color)*(shine+.19*np.exp(-edge*29))[:,None]
        out[mask,:3] = color
        out[mask,3] = 255

    top, bottom = np.array([0,14,0]), np.array([0,-14,0])
    belt = ring(11.3,0)
    crown, base = ring(6.55,6.25,.18),ring(6.55,-6.25,.18)
    for j in range(6):
        k=j+1
        facet(top,crown[j],crown[k],.05)
        facet(crown[j],belt[j],belt[k],-.10)
        facet(crown[j],crown[k],belt[k],.12)
        facet(base[j],belt[j],belt[k],.04)
        facet(base[j],base[k],belt[k],-.11)
        facet(bottom,base[j],base[k],.15)
    # A moving point of light on the cut, fading at grazing angles.
    for p in (crown,base):
        for x,y,z in p[:6]:
            if z<=0: continue
            power=max(0,1-abs(x-(-3 if y>0 else 3))/4)**2
            if power<.001: continue
            dx,dy=abs(X-x),abs(Y-y)
            star=np.exp(-dx*dx-dy*dy)+np.exp(-dx*3-dy*.47)+np.exp(-dy*3-dx*.47)
            out[:,:,:3]+=(255-out[:,:,:3])*np.minimum(1,star*power*1.75)[:,:,None]
    return Image.fromarray(np.clip(out,0,255).astype('uint8')).resize((WIDTH,HEIGHT),Image.Resampling.LANCZOS)


if __name__ == '__main__':
    atlas = Image.new('RGBA',(10*WIDTH,6*HEIGHT))
    for i in range(COUNT):
        atlas.paste(render(i/COUNT),((i%10)*WIDTH,(i//10)*HEIGHT))
    path = Path(__file__).resolve().parents[1]/'DestinyLauncher/Assets/Brand/server-emerald.png'
    atlas.save(path,optimize=True)
    print(path, path.stat().st_size)
