import ctypes,subprocess
from pathlib import Path
out=Path(__file__).resolve().parents[1]/'Assets/Resources/Audio/Announcer';out.mkdir(parents=True,exist_ok=True)
f=ctypes.CDLL('/lib/x86_64-linux-gnu/libflite.so.1',mode=ctypes.RTLD_GLOBAL);v=ctypes.CDLL('/lib/x86_64-linux-gnu/libflite_cmu_us_rms.so.1')
f.flite_init();v.register_cmu_us_rms.argtypes=[ctypes.c_char_p];v.register_cmu_us_rms.restype=ctypes.c_void_p;voice=v.register_cmu_us_rms(None)
f.flite_text_to_speech.argtypes=[ctypes.c_char_p,ctypes.c_void_p,ctypes.c_char_p];f.flite_text_to_speech.restype=ctypes.c_float
for name,line in {'eliminated':'Hostile eliminated.','headshot':'Precision confirmed.','double':'Two hostiles down.','chain':'Area cleared. Keep moving.','start':'Weapons ready. Move out.','end':'Operation complete.'}.items():
 raw='/tmp/saltline-'+name+'.wav';f.flite_text_to_speech(line.encode(),voice,raw.encode())
 subprocess.run(['ffmpeg','-v','error','-y','-i',raw,'-af','highpass=f=260,lowpass=f=3400,acompressor=threshold=0.12:ratio=3:attack=8:release=100,alimiter=limit=0.85','-ar','24000','-ac','1',str(out/(name+'.wav'))],check=True)
print('Generated 6 original radio announcements',sum(x.stat().st_size for x in out.glob('*.wav')),'bytes')
