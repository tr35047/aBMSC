"""Generate redistributable synthesized audio and a BMS playback example."""
import math
from pathlib import Path
import struct
import wave

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "artifacts" / "demo"
OUT.mkdir(parents=True, exist_ok=True)


def write_tone(name, duration, frequencies, gain):
    rate = 44100
    frames = bytearray()
    for i in range(round(duration * rate)):
        t = i / rate
        envelope = min(t * 100, 1) * min((duration - t) * 20, 1)
        if duration < 2:
            envelope *= math.exp(-t * 6)
        sample = sum(math.sin(2 * math.pi * hz * t) for hz in frequencies)
        value = round(sample / len(frequencies) * envelope * gain * 32767)
        frames.extend(struct.pack("<hh", value, value))
    with wave.open(str(OUT / name), "wb") as audio:
        audio.setnchannels(2)
        audio.setsampwidth(2)
        audio.setframerate(rate)
        audio.writeframes(frames)


write_tone("background.wav", 12, [130.8128, 164.8138, 195.9977], 0.06)
write_tone("c.wav", 0.65, [523.2511], 0.18)
write_tone("e.wav", 0.65, [659.2551], 0.18)
write_tone("g.wav", 0.65, [783.9909], 0.18)
(OUT / "demo.bms").write_text("""#PLAYER 1
#TITLE aBMSC Demo
#ARTIST aBMSC
#BPM 120
#BPM01 180
#STOP01 48
#LNTYPE 1
#WAV01 background.wav
#WAV02 c.wav
#WAV03 e.wav
#WAV04 g.wav
#00001:01
#00011:02020202
#00012:00030003
#00111:02000200
#00112:00030003
#00113:04000400
#00208:01
#00251:02000200
#00212:00030003
#00309:01
#00311:02020202
#00411:02000200
#00412:00030003
#00413:04000400
""", encoding="ascii")
print(OUT)
