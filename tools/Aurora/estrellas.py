"""Render Destiny audition cues from the Tatnik-Estrellitas sound kit.
Requires FFmpeg, NumPy and SciPy. Only WAV members are read from the archive.
"""
import argparse
from functools import lru_cache
import io
from pathlib import Path
import re
import subprocess
import warnings
import zipfile

import numpy as np
from scipy import signal
from scipy.io import wavfile

ROOT = Path(__file__).resolve().parents[2]
SR = 48000
N = round(SR * 3.05)
t = np.arange(N) / SR
frame = 155 / 182 / 24
strike, sweep, crest = 10 * frame, 56 * frame, 44 * frame
banks = {
    "p": ("UR1_{}_pp_RR1", {36:"C2",43:"G2",48:"C3",55:"G3",60:"C4",67:"G4",72:"C5"}),
    "h": ("KSHarp_{}_mf", {52:"E3",55:"G3",59:"B3",62:"D4",65:"F4",69:"A4",72:"C5",76:"E5"}),
    "c": ("susvib_{}_v1_1", {36:"C1",43:"G1",50:"D2",53:"F2",57:"A2",60:"C3",64:"E3"}),
    "v": ("VlnEns_susVib_{}_v1", {62:"D3",69:"A3",72:"C4",76:"E4"}),
}

def filt(x, lo, hi, order=2):
    for f, kind in [(lo, "highpass"), (hi, "lowpass")]:
        x = signal.sosfilt(signal.butter(order, f, fs=SR, btype=kind, output="sos"), x, axis=0)
    return x

def gauss(mid, left, right):
    return np.exp(-.5*((t-mid)/np.where(t<mid,left,right))**2)

def put(bus, x, start, gain, pan=0, attack=.004, release=.065):
    i = round(SR * start)
    count = min(len(x), N-i)
    if count <= 0:
        return
    x = x[:count].reshape(count,-1)
    a = np.minimum(t[:count]/attack, (count/SR-t[:count])/release)
    bus[i:i+count] += x*(gain*np.clip(a,0,1)**1.5)[:,None]*np.sqrt([1-pan,1+pan])

def loudness(x):
    p = subprocess.run(["ffmpeg","-nostats","-hide_banner","-f","f32le","-ar",str(SR),
        "-ac","2","-i","pipe:0","-af","ebur128=peak=true","-f","null","-"],
        input=x.astype("<f4").tobytes(), capture_output=True, check=True)
    log = p.stderr.decode().split("Integrated loudness:")[-1]
    return float(re.search(r"I:\s+(-?[\d.]+)",log)[1]), float(re.search(r"Peak:\s+(-?[\d.]+)",log)[1])

def render(kit, out, *, savia_bed=False):
    @lru_cache(None)
    def read(name):
        data = kit.read("Tatnik-Estrellitas/orchestra/"+name+".wav")
        with warnings.catch_warnings():
            warnings.simplefilter("ignore",wavfile.WavFileWarning)
            rate, x = wavfile.read(io.BytesIO(data))
        x = x.astype(float).reshape(len(x),-1)
        first = np.argmax(abs(x).max(1) > abs(x).max()*.047)
        return rate,x[max(0,first-280):rate*5]

    def sample(name,d,speed,lo,hi):
        rate,x = read(name)
        q = t[:int(d*SR)]*speed*rate
        q = q[q<len(x)]
        y = np.stack([np.interp(q,np.arange(len(ch)),ch) for ch in x.T],axis=1)
        y = filt(y,lo,hi)
        return y/max(np.quantile(abs(y),.997),abs(y).max()*.48,1e-8)

    def note(inst,start,key,d,gain,pan=0,reverse=False):
        pattern,notes = banks[inst]
        near = min(notes,key=lambda k:abs(k-key))
        shift = (.085 if inst=="h" else 0)+rng.uniform(-.019,.019)
        x = sample(pattern.format(notes[near]),d,2**((key-near+shift)/12),
                   39 if key<48 else 73,4500 if inst=="p" else 10600)
        put(music,x[::-1] if reverse else x,start,gain,pan,
            min(.28,.30*d) if inst in "cv" else .003, .028 if reverse else min(.45,.36*d))

    def hit(name,start,d,gain,pan,speed,cut,reverse=False):
        x = sample(name,d,speed,31,cut)
        put(fx,x[::-1] if reverse else x,start,gain,pan,.001,min(.18,.22*d))

    def glass(start,key,gain,d,pan):
        u = t[:int(SR*d)]
        f = 440*2**((key-69)/12)
        x = np.zeros_like(u)
        for ratio,weight,life in [(1,.65,.66),(1.0016,.34,.62),(2.003,.18,.37),
                                  (2.72,.07,.17),(4.092,.056,.11),(5.68,.027,.086)]:
            if f*ratio < 21000:
                x += weight*np.sin(2*np.pi*u*f*ratio+rng.random()*2)*np.exp(-u/(d*life*.48))
        put(fx,x,start,gain,pan,.008,d*.35)

    def space(bus,duration,lo,hi,delay,spread):
        wet = np.zeros_like(bus)
        u = np.arange(round(SR*duration))/SR
        for ch in range(2):
            ir = filt(rng.normal(size=len(u)),lo,hi)*np.exp(-6.2*u/duration)
            ir[:int(SR*(delay+.004*ch))] = 0
            ir /= np.linalg.norm(ir)
            dry = bus[:,ch]*(.5+spread*.5)+bus[:,1-ch]*(.5-spread*.5)
            wet[:,ch] = signal.fftconvolve(dry,ir)[:N]
        return wet

    def texture(lo,hi):
        x = filt(rng.normal(size=N),lo,hi,3)
        return x/np.sqrt(np.mean(x*x)+1e-14)

    def wind(mid,width,level,travel):
        pan = travel*np.tanh(9*(t-mid))
        for lo,hi,g,ofs in [(54,154,.047,.008),(138,480,.055,-.036),(650,1740,.019,-.062),
                            (2240,10200,.012,-.043),(5300,13200,.0063,.16)]:
            pos = pan*(.34 if hi<240 else .98)
            x = texture(lo,hi)*gauss(mid+ofs*width,.128*width,.213*width)*g*level
            air[:] += x[:,None]*np.sqrt(np.stack([1-pos,1+pos],axis=1))

    for index,name in enumerate(["01-Lucero","02-Savia","03-Polvo-de-oro","04-Boreal"]):
        if savia_bed and index != 1:
            continue
        rng = np.random.default_rng(4872+index)
        music,fx,air = (np.zeros((N,2)) for _ in range(3))
        # One rounded attack at the rim flash, with felt piano and a bowed octave.
        wind(.213,.68,.72,-.55)
        note("h",.015,69,.33,.060,.36,True)
        note("c",.016,50,1.26,.061,-.19)
        note("p",strike-.018,38,2.52,[.166,.14,.137,.186][index])
        note("p",strike+.006,57,1.86,.080,-.17)
        hit("BDrumNewhit_v4_rr1_Sum",strike-.044,1.65,.157,0,.89,640)
        hit("susCymb1-hitstick_pp_rr1",
            .025,.31,.026,.32,1.13,8100,True)
        glass(strike,62,[.069,.047,.089,.042][index],1.95,.05)
        if index==0:
            # Tatnik's A-E-D contour, with the last attack at the centre of the swipe.
            note("h",strike,62,1.66,.068,.14)
            for when,key,p,g in [(1.201,69,-.44,.101),(crest+.006,76,-.29,.111),(sweep+.082,74,.19,.118)]:
                note("h",when,key,1.76,g,p)
                note("p",when+.018,key-12,1.83,g*.80,p*.55)
                glass(when+.02,key+12,g*.39,1.66,p)
        elif index==1:
            note("h",strike,62,2.34,.124,-.16)
            note("h",strike+.026,74,2.18,.075,.28)
            note("v",.55,69,2.48,.036,.22)
            note("v",.91,66,2.09,.022,-.27)
            note("h",1.04,74,.65,.075,-.18,True)
            for j in range(16):
                u = (j+rng.uniform(-.38,.38))/15
                p = rng.uniform(-.67,.67)
                hit("wood_click2_mp",.62+.86*u,.092,.0048*rng.uniform(.38,1),p,.55+u*.86,2950)
                hit("shake2",.66+.88*u,.128,.0029,-p,.9,6150)
        elif index==2:
            note("h",strike+.008,76,1.93,.092,.13)
            glass(strike+.014,86,.041,1.67,.22)
            glass(strike+.01,81,.034,1.47,-.15)
            note("h",1.10,81,.695,.055,-.3,True)
        else:
            note("p",strike-.012,26,2.58,.118)
            note("h",strike,57,2.01,.11,.19)
            note("c",.051,38,2.61,.084,.13)
            hit("BDrumNewhit_v4_rr1_Sum",strike-.04,1.95,.104,-.06,.66,480)
            note("v",.69,69,2.33,.045,-.18)
            note("v",1.06,66,1.98,.028,.24)
            note("h",1.075,74,.689,.077,-.31,True)
            note("p",sweep-.065,38,1.07,.112,0)
            note("h",sweep-.022,81,1.08,.054,.29)
            hit("BDrumNewhit_v4_rr1_Sum",sweep-.10,1.06,.093,.02,1.08,680)

        # Follow the logo's left-to-right light, rather than the ad's reverse pass.
        wind(sweep-.048,.92,[.63,.48,.44,1.02][index],.74)
        dust,level,bell,speed = [(35,1.1,.061,1.62),(33,.92,.056,1.47),
                                 (68,1.03,.107,1.96),(41,1.17,.074,1.72)][index]
        for j in range(dust):
            u = rng.uniform()
            key = rng.choice([81,86,88,90,93,98,102]) + (7 if index==2 else 0)
            pan = np.clip(1.41*(u-.48)+rng.uniform(-.18,.18),-.91,.91)
            glass(crest+.87*u,key,level*rng.uniform(.006,.021),
                  rng.uniform(.167,.58)*(.68 if index==2 else 1),pan)
        hit("BellTree_Stroke1_v1_Sum",crest+.06,1.28,bell,.08,speed,13200)
        if index==2:
            hit("BellTree_Stroke1_v1_Sum",crest+.24,.89,.046,.41,2.31,15200)
        tail = .5+.5*np.cos(np.pi*np.clip((t-2.47)/.57,0,1))
        envelope = tail[:,None]*np.clip(t/.015,0,1)[:,None]

        def room(bus):
            dry = bus.copy()
            for gap,gain in [(.094,.092),(.181,.072),(.309,.047)]:
                k = int(SR*gap)
                dry[k:] += bus[:-k,::-1]*gain
            wet = space(dry,2.36,225,7200,.027,.48)
            return filt(dry+wet*(.29+.15*gauss(sweep,.57,.74)[:,None])+air+
                        .33*space(air,1.38,145,4600,.017,.68),34,16900)

        # Keep the exact random sequence, room response and level of Savia's effects.
        room_seed = rng.bit_generator.state
        x = np.tanh(room(music+fx)*1.82)*envelope
        gain = 10**((-25.4-loudness(x)[0])/20)
        if savia_bed:
            rng.bit_generator.state = room_seed
            return np.tanh(room(fx)*1.82)*envelope*gain
        x *= gain
        print(name,loudness(x))
        assert abs(x).max()<.95
        wavfile.write(out/(name+".wav"),SR,np.rint(32767*x).astype("<i2"))

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("kit",type=Path)
    parser.add_argument("--output",type=Path,default=ROOT/"artifacts/redesign/preflight-release/estrellas")
    args=parser.parse_args()
    args.output.mkdir(parents=True,exist_ok=True)
    with zipfile.ZipFile(args.kit) as kit:
        render(kit,args.output)
