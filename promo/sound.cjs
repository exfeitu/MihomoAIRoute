const fs = require('fs'),
  s = require('./script.json'),
  fps = 30,
  hz = 22050,
  step = hz / fps
process.chdir(__dirname)
let t = 0,
  parts = [],
  v = [],
  peak = 1
for (let i = 0; i < s.length; i++) {
  let b = fs.readFileSync('out/voice/' + i + '.wav'),
    a = b.indexOf('data') + 8,
    j = b.length - 2
  if (a < 8 || b.readUInt32LE(24) !== hz || b.readUInt16LE(22) !== 1 || b.readUInt16LE(34) !== 16)
    throw Error('Expected mono 22050 Hz 16-bit WAV: ' + i)
  while (j > a && Math.abs(b.readInt16LE(j)) < 100) j -= 2
  let start = t,
    voice = Math.ceil((j - a) / 2 / step)
  t += voice + (i === s.length - 1 ? 37 : i === 2 || i === 9 ? 7 : 13)
  let buf = Buffer.alloc(2 * step * (t - start))
  b.copy(buf, step * 2 * 3, a, j + 2)
  for (let k = 0; k < buf.length; k += 2) peak = Math.max(peak, Math.abs(buf.readInt16LE(k)))
  parts.push(buf)
  v.push({ start, end: t, voice, text: s[i][0] })
}
let pcm = Buffer.concat(parts)
for (let k = 0; k < pcm.length; k += 2) pcm.writeInt16LE(Math.round((pcm.readInt16LE(k) * 27300) / peak), k)
fs.writeFileSync('out/speech.pcm', pcm)
fs.writeFileSync('out/timing.json', JSON.stringify(v, null, 2))
const stamp = (f) => new Date((f * 1000) / fps).toISOString().slice(11, 23).replace('.', ',')
fs.writeFileSync(
  'out/字幕.srt',
  v
    .map(({ start, end, text }, i) => [i + 1, stamp(start) + ' --> ' + stamp(end), text].join('\n'))
    .join('\n\n'),
)
console.log({ peak, t, duration: t / fps })
