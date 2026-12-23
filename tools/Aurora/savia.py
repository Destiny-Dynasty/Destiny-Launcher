"""One struck virtual instrument over Savia's effects, with no melodic accompaniment."""
import argparse
from pathlib import Path
import zipfile

import numpy as np
from scipy import signal
from scipy.io import wavfile

from estrellas import ROOT, SR, N, t, strike, crest, filt, loudness, render

# Each mode has an independent ratio, strength, decay time and slight
# frequency split. The first patch keeps the upper partials of sound.cjs.
# Nothing here reads a recording of a real-world bell.
PATCHES = {
    "01-Engaste": (293.665, .18, [
        (.25,.34,.28,.002), (.5,.43,.63,.003), (1,1,.48,.0015),
        (2.003,.32,.33,.003), (2.708,.115,.134,.004), (4.092,.095,.088,.003),
        (5.45,.044,.058,.005), (7.21,.036,.041,.002)]),
    "02-Obsidiana": (192, .29, [
        (.334,.31,.44,.002), (.501,.54,.83,.002), (1,.85,.67,.0028),
        (1.338,.17,.44,.0035), (1.997,.43,.46,.003), (2.671,.31,.37,.0034),
        (3.158,.128,.29,.002), (4.034,.21,.13,.001), (5.25,.072,.097,.003),
        (6.72,.075,.078,.0013), (9.21,.048,.034,.003)]),
    "03-Vitral": (440, .23, [
        (.25,.42,.39,.0015), (.5,.72,.51,.002), (1,.73,.55,.0016),
        (1.498,.45,.37,.002), (2.01,.18,.44,.0027), (2.66,.18,.25,.0011),
        (3.98,.12,.21,.0031), (5.14,.07,.14,.002), (7.89,.037,.059,.0015)]),
    "04-Corona": (293.665, .34, [
        (.25,.61,.53,.002), (.5,.88,.75,.0027), (1,.91,.68,.0035),
        (1.199,.13,.32,.0017), (1.502,.31,.52,.002), (2.004,.45,.35,.0024),
        (2.701,.21,.24,.003), (3.036,.21,.33,.0016), (4.081,.17,.167,.0025),
        (5.48,.068,.121,.003), (6.88,.073,.087,.0018), (9.17,.038,.041,.003)]),
    "05-Aurea": (587.33,.27, [
        (.125,.72,.46,.002),(.25,.42,.59,.002),(.5,.30,.64,.002),
        (1,.94,.63,.0016),(2.007,.26,.40,.003),(2.739,.11,.17,.002),
        (4.10,.08,.09,.003)])
}

def instrument(name):
    root, space, modes = PATCHES[name]
    rng = np.random.default_rng(3580)
    u = np.maximum(0, t-strike)
    stereo = np.zeros((N,2))
    for ratio, level, decay, split in modes:
        freq = root * ratio
        attack = .0012 + .011/(1+ratio*2.7)
        env = (1-np.exp(-u/attack))*np.exp(-u/decay)
        phase = rng.uniform(0,2*np.pi)
        # A pair of close modes creates slow beats instead of a sterile sine.
        for side, weight in ((-1,.61),(1,.39)):
            bend = .00021*freq*(1-np.exp(-u*48))
            angle = 2*np.pi*(u*freq*(1+side*.5*split)+bend)
            wave = np.sin(angle+phase+side*.15)*weight*env*level
            stereo += wave[:,None]*np.sqrt([1-.31*side,1+.31*side])
    # The short, bright modes of the rim separate the harder mallets from felt.
    rim = {
        "05-Aurea": [(1.997,.38,.34),(2.517,.115,.178),(3.97,.14,.149),
                     (5.379,.103,.134),(6.26,.071,.06),(8.495,.055,.058)],
        "02-Obsidiana": [(2.78,.46,.48),(5.41,.31,.24),(8.94,.24,.119),
                         (13.29,.13,.071),(18.37,.068,.032)],
        "03-Vitral": [(2.006,.59,.49),(3.031,.37,.33),(4.12,.28,.26),
                      (5.65,.29,.112),(8.17,.13,.061)],
        "04-Corona": [(1.995,.28,.47),(2.687,.35,.39),(4.025,.34,.27),
                      (5.35,.21,.166),(6.134,.14,.171),(8.31,.13,.081),
                      (10.775,.068,.057)]
    }
    for ratio,gain,life in rim.get(name,[]):
        start = u + .001
        f = root*ratio
        phase = 2*np.pi*f*start + rng.uniform(0,2*np.pi)
        tone = .72*np.sin(phase)+.28*np.sin(phase+2*np.pi*start*f*.00173)
        stereo += (tone*gain*(1-np.exp(-u*1230))*np.exp(-u/life))[:,None]
    # Mallet contact and the low thud belong to the same strike.
    tap = filt(rng.standard_normal(N), 460, 4400)
    contact = tap*(1-np.exp(-u*1350))*np.exp(-u*99)
    body = np.sin(2*np.pi*(73.416*u+1.13*(1-np.exp(-u*16))))
    stereo += (.18*contact+.57*body*np.exp(-u*6.1)*(1-np.exp(-u*115)))[:,None]
    if name=="04-Corona":
        # A sympathetic octave swells under the branches, without a second attack.
        stereo += (.52*(1-np.exp(-u*3.7))*np.exp(-u*.9)*
                   np.sin(2*np.pi*root*.5*u))[:,None]
    dry = np.tanh(.78*stereo)
    wet = np.zeros_like(dry)
    for ch in range(2):
        ir = filt(rng.standard_normal(N),105,5900)*np.exp(-t*7.3)
        ir[t < .019+ch*.006] = 0
        ir /= np.linalg.norm(ir)
        wet[:,ch] = signal.fftconvolve(dry.mean(axis=1),ir)[:N]
    # No new bell energy during the glints. The samples from crest onwards
    # are bit-identical across all four variants.
    release = .5+.5*np.cos(np.pi*np.clip((t-crest+.39)/.39,0,1))
    return (dry + space*wet)*release[:,None]

def audition(archive, out):
    out.mkdir(parents=True,exist_ok=True)
    with zipfile.ZipFile(archive) as kit:
        bed = render(kit, out, savia_bed=True)
    floor = loudness(bed)[0]
    print("Savia FX",floor)
    for name in PATCHES:
        bell = instrument(name)
        gain = .16
        for _ in range(10):
            mix = bed + gain*bell
            measured, peak = loudness(mix)
            if abs(measured+25.4)<.05:
                break
            gain *= 10**((-25.4-measured)*.072)
        print(name,measured,peak)
        assert peak < -1 and abs(measured+25.4)<.15
        wavfile.write(out/(name+".wav"),SR,np.rint(32767*mix).astype("<i2"))

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("kit",type=Path)
    parser.add_argument("--output",type=Path,default=ROOT/"artifacts/redesign/preflight-release/savia")
    args=parser.parse_args()
    audition(args.kit,args.output)
