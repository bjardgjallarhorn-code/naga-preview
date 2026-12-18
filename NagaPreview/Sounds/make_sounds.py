# Synthesizes Naga Preview's built-in alert sounds (original, made for this app).
import numpy as np, wave, sys, os
from scipy.signal import fftconvolve, butter, sosfilt
SR = 44100
rng = np.random.default_rng(7)

def t(sec): return np.arange(int(SR * sec)) / SR

def env(n, attack=0.004, release=0.02):
    e = np.ones(n)
    a = max(1, int(SR * attack)); r = max(1, int(SR * release))
    e[:a] = np.linspace(0, 1, a) ** 2
    e[-r:] *= np.linspace(1, 0, r) ** 2
    return e

def place(buf, sig, at):
    i = int(SR * at); buf[i:i + len(sig)] += sig[:max(0, len(buf) - i)]

def room(x, mix=0.12, length=0.35, tau=0.09):
    n = int(SR * length)
    ir = rng.standard_normal(n) * np.exp(-np.arange(n) / (SR * tau))
    ir = sosfilt(butter(2, 5000, 'low', fs=SR, output='sos'), ir)
    ir /= np.sqrt(np.sum(ir ** 2))
    wet = fftconvolve(x, ir)[:len(x)]
    return x + mix * wet / (np.max(np.abs(wet)) + 1e-9) * np.max(np.abs(x))

def lowpass(x, hz): return sosfilt(butter(2, hz, 'low', fs=SR, output='sos'), x)
def highpass(x, hz): return sosfilt(butter(2, hz, 'high', fs=SR, output='sos'), x)

def finish(x, rms_db=-17.0, peak_db=-1.0, tail=0.02):
    x = highpass(x, 120)
    x = x / (np.sqrt(np.mean(x[np.abs(x) > 1e-4] ** 2)) + 1e-12) * 10 ** (rms_db / 20)
    peak = np.max(np.abs(x)); limit = 10 ** (peak_db / 20)
    if peak > limit: x *= limit / peak
    r = int(SR * tail); x[-r:] *= np.linspace(1, 0, r)
    return x

def sonar_ping():
    n = int(SR * 1.5); out = np.zeros(n)
    tt = t(0.9)
    f = 1180 * (1 - 0.03 * tt / tt[-1])
    ph = 2 * np.pi * np.cumsum(f) / SR
    tone = (np.sin(ph) + 0.28 * np.sin(2 * ph) + 0.06 * np.sin(3 * ph)) * np.exp(-tt / 0.28) * env(len(tt), 0.003, 0.05)
    place(out, tone, 0)
    place(out, lowpass(tone, 2500) * 0.33, 0.30)
    place(out, lowpass(tone, 1800) * 0.12, 0.60)
    return finish(room(out, 0.18, 0.6, 0.18))

def bell(freq, sec=1.0):
    tt = t(sec); x = np.zeros_like(tt)
    for ratio, amp, tau in [(1, 1, 0.45), (2.0, 0.35, 0.28), (3.01, 0.16, 0.18), (4.17, 0.07, 0.12), (5.43, 0.03, 0.08)]:
        x += amp * np.sin(2 * np.pi * freq * ratio * tt) * np.exp(-tt / tau)
    return x * env(len(tt), 0.002, 0.08)

def bridge_chime():
    out = np.zeros(int(SR * 1.35))
    place(out, bell(880.0), 0.0)
    place(out, bell(1318.51) * 0.9, 0.17)
    return finish(room(out, 0.15, 0.5, 0.15))

def klaxon_blast(sec=0.34):
    tt = t(sec)
    f = 390 + 150 * (tt / sec) ** 0.6 + 6 * np.sin(2 * np.pi * 9 * tt)
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = np.zeros_like(tt)
    for k in range(1, 14):          # band-limited saw
        x += np.sin(k * ph) / k * (1 if k * 540 < 7000 else 0)
    x = lowpass(x, 2600)
    return x * env(len(tt), 0.015, 0.05)

def red_alert():
    out = np.zeros(int(SR * 0.95))
    place(out, klaxon_blast(), 0.0)
    place(out, klaxon_blast(), 0.46)
    return finish(room(out, 0.1, 0.3, 0.06), rms_db=-16.5)

def beep(freq, sec):
    tt = t(sec)
    x = np.sin(2 * np.pi * freq * tt) + 0.18 * np.sin(2 * np.pi * 3 * freq * tt) + 0.06 * np.sin(2 * np.pi * 5 * freq * tt)
    return x * env(len(tt), 0.003, 0.012)

def triple_beep():
    out = np.zeros(int(SR * 0.62))
    for i in range(3): place(out, beep(1760.0, 0.085), i * 0.14)
    return finish(room(out, 0.1, 0.25, 0.05), rms_db=-18.0)

def chirp(f0, f1, sec):
    tt = t(sec)
    f = f0 * (f1 / f0) ** (tt / sec)
    ph = 2 * np.pi * np.cumsum(f) / SR
    return (np.sin(ph) + 0.22 * np.sin(2 * ph)) * env(len(tt), 0.004, 0.025)

def comms_chirp():
    out = np.zeros(int(SR * 0.6))
    place(out, chirp(700, 1900, 0.11), 0.0)
    place(out, chirp(700, 2300, 0.13), 0.17)
    place(out, beep(2300, 0.05) * 0.6, 0.33)
    return finish(room(out, 0.12, 0.3, 0.07), rms_db=-18.0)

def write(path, x):
    pcm = np.clip(np.round(x * 32767), -32768, 32767).astype('<i2')
    with wave.open(path, 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes(pcm.tobytes())

out_dir = sys.argv[1]
for name, fn in [('ping', sonar_ping), ('chime', bridge_chime), ('klaxon', red_alert), ('beeps', triple_beep), ('chirp', comms_chirp)]:
    x = fn()
    assert np.all(np.isfinite(x))
    write(os.path.join(out_dir, name + '.wav'), x)
    nz = x[np.abs(x) > 1e-4]
    print(f"{name:7s} {len(x)/SR:.2f}s peak {20*np.log10(np.max(np.abs(x))):6.1f} dBFS  rms {20*np.log10(np.sqrt(np.mean(nz**2))):6.1f} dBFS  start {x[0]:+.4f} end {x[-1]:+.4f}")
