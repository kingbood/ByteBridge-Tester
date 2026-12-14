"""Original 80 BPM instrumental and foley for the assembly, dives and final lock-up."""
import numpy as np,wave
from scipy.signal import butter,sosfilt
sr=44100
rng=np.random.default_rng(42)
track=np.zeros((49*sr,2))
pi=np.pi
def timeline(d): return np.arange(int(sr*d))/sr
def place(at,x,pan=0):
    a=round(at*sr); i=max(0,-a); j=min(len(x),len(track)-a)
    if j>i:track[a+i:a+j]+=x[i:j,None]*np.sqrt([.5-.44*pan,.5+.44*pan])
def noise(t,lo,hi):
    return sosfilt(butter(3,[lo,hi],btype='bandpass',fs=sr,output='sos'),rng.normal(size=len(t)))
def frequency(n):return 440*2**((n-69)/12)
def note(at,n,length,level,pan,pad=False):
    t=timeline(length)
    env=(1-np.exp(-t/(.35 if pad else .009)))*np.exp(-t*(.33 if pad else 3))*np.minimum(1,(length-t)*5)
    w=2*pi*frequency(n)*t
    if pad:
        x=.56*np.sin(w+pan)+.41*np.sin(w*1.003-pan)+.22*np.sin(w*2.002)
    else:x=np.sin(w+.56*np.sin(w*2)*np.exp(-t*9))+.16*np.sin(3.003*w)
    place(at,level*env*x,pan)
    if not pad:
        place(at+.5625,.29*level*env*x,-pan);place(at+1.125,.12*level*env*x,pan)
def whoosh(at):
    t=timeline(1.34);a=np.exp(-np.abs(t-.82)*6)
    for pan in (-.81,.81):
        place(at-.82,.4*a*noise(t,240,2400)+.21*a*a*noise(t,1700,7400),pan)
    place(at-.82,a*.075*np.sin(2*pi*(63*t+106*t*t)))
def kick(at,k):
    t=timeline(.55)
    place(at,k*.38*np.sin(2*pi*(44*t+4.4*(1-np.exp(-t*25))))*np.exp(-8*t))
    place(at,k*.133*noise(t,300,4500)*np.exp(-85*t))
chords=[[38,45,53,60,64,69],[34,41,53,57,60,65],[41,48,57,60,64,67],[36,43,52,55,62,67],
        [38,45,53,60,64,69],[34,41,50,57,60,65],[36,43,55,60,62,64],[38,45,53,57,64,69]]
for j,ch in enumerate(chords):
    start=1+j*6
    for i,n in enumerate(ch):
        note(start-.45,n,7.53,.125 if i<2 else .071,(-1)**i*(.18+i*.105),True)
    for i in range(8):
        at=start+i*.75
        if j==7 and i>3:break
        kick(at,1 if i%2==0 else .44)
        if i%2:
            t=timeline(.31)
            place(at,.12*noise(t,600,3700)*np.exp(-14*t),.15)
        if j<7:
            t=timeline(.21)
            place(at+.375,.075*noise(t,6100,12800)*np.exp(-25*t),.63*(-1)**i)
            for m in range(2):
                k=2+[0,2,1,3,2,1,3,1][(2*i+m+j)%8]
                if (i+m)%3!=1:note(at+m*.375,ch[k]+12,1.96,.052 if m else .103,(-1)**k*.59)
            note(at,ch[0]-(12 if i%4==0 else 0),.7,.157,0)
    if j!=0:whoosh(start)
    if 0<j<7:
        whoosh(start+2.64)
        for i in range(3):note(start+2.87+i*.143,ch[3+i]+19,.59,.05,i*.57-.51)
for i in range(7):
    end=1.81+i*.596
    t=timeline(.22)
    place(end,.32*noise(t,430,4800)*np.exp(-47*t)+.18*np.sin(t*2*pi*274)*np.exp(-35*t),.35)
    place(end-.44,.17*noise(t,160,1190)*np.exp(-np.abs(t-.148)*13),(-1)**i*.61)
for i,n in enumerate([69,76,81]):note(45.25+.1875*i,n,2.4,.15,.23*i)
t=timeline(49)
track*=np.minimum(1,np.minimum(t*2,(49-t)*.58))[:,None]
samples=np.int16(np.tanh(track*1.53)*29000)
with wave.open('cache/score.wav','wb') as f:
    f.setparams((2,2,sr,0,'NONE','NONE'))
    f.writeframes(samples.tobytes())
