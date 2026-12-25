const { createCanvas, loadImage } = require('@napi-rs/canvas'),
  fs = require('fs'),
  { spawn } = require('child_process'),
  { once } = require('events')
process.chdir(__dirname)
fs.mkdirSync('out', { recursive: true })
const render = process.argv[2] === 'go'
const W = 1920,
  H = 1080,
  fps = 30,
  cv = createCanvas(W, H),
  g = cv.getContext('2d'),
  seq = render ? require('./out/timing.json') : require('./timing.json'),
  N = seq.at(-1).end
const ink = '#1e202a',
  bg = '#FAF7EF',
  orange = '#cf4524',
  green = '#007869',
  muted = '#625e59',
  hair = '#D8D5CB',
  navy = '#141C2A',
  mint = '#58e0ba',
  gold = '#FFC553'
let frame, t, i, local, logo, dark, fg, gray, accent, line, card
const clamp = (x) => Math.max(0, Math.min(1, x)),
  ease = (x) => 1 - (1 - clamp(x)) ** 3
const age = (k) => (frame - seq[k].start) / fps
function box(x, y, w, h, r, c, b, l = 2) {
  g.beginPath()
  g.roundRect(x, y, w, h, r)
  if (c) {
    g.fillStyle = c
    g.fill()
  }
  if (b) {
    g.lineWidth = l
    g.strokeStyle = b
    g.stroke()
  }
}
function stroke(x, y, X, Y, c, w = 2) {
  g.beginPath()
  g.moveTo(x, y)
  g.lineTo(X, Y)
  g.lineWidth = w
  g.strokeStyle = c
  g.stroke()
}
function dot(x, y, r, c) {
  g.beginPath()
  g.arc(x, y, r, 0, Math.PI * 2)
  g.fillStyle = c
  g.fill()
}
function text(s, x, y, z, col = fg, weight = 700, align = 'left', width = 1700) {
  g.font = weight + ' ' + z + 'px "Noto Sans SC","Microsoft YaHei"'
  g.textAlign = align
  g.textBaseline = 'middle'
  g.fillStyle = col
  let w = g.measureText(s).width
  g.fillText(s, x, y, Math.min(width, w + 3))
  return Math.min(w, width)
}
const center = (s, x, y, z, c = fg, w = 700, m = 1660) => text(s, x, y, z, c, w, 'center', m)
function enter(a, f, dy = 32, sec = 0.42) {
  let k = ease(a / sec)
  if (k <= 0) return
  g.save()
  g.globalAlpha *= k
  g.translate(0, (1 - k) * dy)
  f(k)
  g.restore()
}
function cat(x, y, z) {
  g.save()
  g.translate(x, y)
  g.rotate(0.032 * Math.sin(t * 3))
  g.drawImage(logo, -z / 2, -z / 2, z, z)
  g.restore()
}
function flow(x1, y1, x2, y2, color, l = 9, dir = 1) {
  const m = (x1 + x2) / 2
  g.beginPath()
  g.moveTo(x1, y1)
  g.bezierCurveTo(m, y1, m, y2, x2, y2)
  g.lineWidth = l
  g.strokeStyle = color
  g.stroke()
  for (let j = 0; j < 3; j++) {
    let k = (t * 0.49 + j / 3) % 1
    if (dir < 0) k = 1 - k
    let h = 1 - k
    dot(
      x1 * h * h * h + 3 * m * k * h + x2 * k * k * k,
      y1 * h * h * (1 + 2 * k) + y2 * k * k * (3 - 2 * k),
      Math.min(l * 0.32, 9),
      '#fff',
    )
  }
}
function heading(a, b) {
  text(a, 126, 236, 76, fg, 900)
  text(b, 1792, 246, 37, gray, 500, 'right', 780)
}
function base() {
  dark = i >= 8 && i <= 14
  fg = dark ? '#f6fbff' : ink
  gray = dark ? '#b4bfd3' : muted
  line = dark ? '#344459' : hair
  accent = dark ? mint : orange
  card = dark ? '#202d40' : '#fff'
  g.fillStyle = dark ? navy : bg
  g.fillRect(0, 0, W, H)
  g.lineCap = 'round'
  cat(148, 85, 73)
  text('Clash AI Route', 202, 86, 43, fg, 800)
  text('模拟数据  /  动画示意', 1794, 86, 34, gray, 500, 'right')
  stroke(125, 144, 1795, 144, line, 2)
  let k = frame / N
  stroke(125, 144, 126 + 1668 * k, 144, accent, 5)
  dot(126 + 1668 * k, 144, 6, accent)
}
function intro() {
  let a = age(0),
    b = age(1),
    kn = ease((a + 0.13) / 2.4)
  text('用上 AI 之后', 128, 328, 75, fg, 700)
  text('流量去哪了？', 117, 478, 138, orange, 900)
  let lines = [
    0.11, 0.2, 0.14, 0.34, 0.24, 0.3, 0.22, 0.52, 0.32, 0.77, 0.84, 0.69, 0.8, 0.99, 0.86, 0.97, 0.82, 0.91,
  ]
  lines.forEach((q, j) => {
    let h = q * (140 + Math.sin(t * 4 + j) * 9) * ease((a - j * 0.07) / 0.45)
    if (h > 0.1) box(133 + j * 42, 759 - h, 28, h, 5, j < 9 ? '#d8ccc1' : j < 13 ? '#f19f75' : orange)
  })
  const x = 1375,
    y = 509
  g.lineWidth = 52
  g.strokeStyle = '#E9E2D6'
  g.beginPath()
  g.arc(x, y, 282, 0, Math.PI * 2)
  g.stroke()
  g.strokeStyle = orange
  g.beginPath()
  g.arc(x, y, 282, -Math.PI * 0.5, -Math.PI * 0.5 + kn * 1.6 * Math.PI)
  g.stroke()
  center('今日代理流量', x, y - 99, 42, muted, 600)
  center((8 * kn).toFixed(2), x, y + 7, 136, ink, 900)
  center('GiB', x, y + 122, 52, orange)
  enter(b, () => {
    dot(141, 845, 9, green)
    text('哪些应用？     哪些节点？', 172, 842, 45, green, 700)
  })
}
function brand() {
  let start = i === 2 || i === 3,
    a = age(start ? 2 : 15)
  for (let j = 0; j < 3; j++) {
    let k = (a * 0.23 + j / 3) % 1
    g.save()
    g.globalAlpha = 0.4 * (1 - k)
    g.strokeStyle = '#E7B879'
    g.lineWidth = 3
    g.beginPath()
    g.arc(504, 500, 216 + 268 * k, 0, Math.PI * 2)
    g.stroke()
    g.restore()
  }
  cat(504, 494 + Math.sin(t * 3) * 10, 376)
  text('Clash AI Route', 862, 374, 103, ink, 900, 'left', 932)
  text(start ? '你的 Windows 托盘工具' : 'MIT 开源  ·  Windows x64', 869, 530, 60, orange, 800)
  enter(a - 0.3, () => {
    text(
      start ? '流量账本   /   AI 自动选路' : 'github.com/exfeitu/MihomoAIRoute',
      871,
      654,
      start ? 52 : 43,
      ink,
      600,
      'left',
      912,
    )
    text(start ? '配合 Clash Party 使用' : '下载与使用说明见视频简介', 871, 736, 38, muted, 500)
  })
}
function ledger() {
  heading('流量账本', '今天    /    本机代理流量')
  let a = age(4),
    b = age(5)
  box(125, 338, 1670, 485, 33, card, hair)
  text('应用排行', 190, 417, 46)
  text('合计  8.00 GiB', 1723, 417, 45, orange, 800, 'right')
  stroke(190, 481, 1723, 481, hair)
  for (let [j, n, num, col] of [
    [0, 'Codex', 6, green],
    [1, 'Chrome', 2, orange],
  ]) {
    let y = 582 + 141 * j,
      p = ease((a - 0.12 - j * 0.15) / 0.9)
    text(n, 195, y, 55)
    box(545, y - 19, 622, 38, 18, '#F0EEE8')
    if (p > 0) box(545, y - 19, (p * 622 * num) / 8, 38, 18, col)
    text((p * num).toFixed(2) + ' GiB', 1510, y, 52, ink, 700, 'right')
    text(Math.round(p * num * 12.5) + '%', 1723, y, 50, col, 800, 'right')
  }
  if (b > 0) {
    let y = 723 - 141 * ease((b - 1.31) / 0.45)
    box(161, y - 59, 1599, 118, 17, null, b < 1.55 ? orange : green, 5)
  }
}
function detail() {
  let rev = i === 7
  heading(
    rev ? '从节点反查应用' : '从应用追到节点',
    rev ? '节点排行   /   使用该节点的应用' : '应用排行   /   使用的节点',
  )
  let x = rev ? 1245 : 125
  box(x, 397, 550, 308, 31, ink)
  center(rev ? '示例节点 01' : 'Codex', x + 275, 493, 67, '#fff', 800)
  center(rev ? '5.00 GiB' : '6.00 GiB', x + 275, 605, 61, gold, 700)
  for (let j = 0; j < 2; j++) {
    let y = 414 + 275 * j,
      tx = rev ? 125 : 1245,
      n = rev ? (j ? 'Chrome' : 'Codex') : '示例节点 0' + (j + 1)
    flow(
      675,
      rev ? y : 516 + j * 70,
      1245,
      rev ? 516 + j * 70 : y,
      j ? '#df8b51' : green,
      j ? 18 : 39,
      rev ? -1 : 1,
    )
    box(tx, y - 96, 550, 192, 26, card, hair)
    center(n, tx + 275, y - 34, 50)
    center((j ? (rev ? '1.00' : '2.00') : '4.00') + ' GiB', tx + 275, y + 40, 48, j ? orange : green)
  }
}
function question() {
  const a = local
  center('延迟低，AI 就一定能用？', 960, 318, 94, fg, 900)
  center('28 ms', 519, 577, 148, mint, 900)
  center('静态资源延迟', 519, 758, 46, gray)
  enter(a - 0.48, () => center('仍可能', 902, 575, 55, gold, 800))
  enter(a - 0.72, () => {
    center('应用页异常', 1370, 580, 79, '#ff987b', 800)
    center('Gemini 匿名检测', 1370, 758, 46, gray)
  })
}
function routes() {
  let fail = i === 13,
    a = age(fail ? 13 : 9),
    sw = fail ? ease((a - 1.82) / 0.55) : ease((age(10) - 0.35) / 0.57)
  heading(fail ? 'Gemini 故障切换' : '普通 AI 自动选路', fail ? '按候选顺位切换' : '仅在合格候选中按延迟选择')
  let x = 125
  for (let j = 0; j < 2; j++) {
    let y = 425 + j * 276,
      chosen = fail ? (j ? sw : 1 - sw) : j ? 0 : sw,
      bad = fail && !j && a > 1
    let c = bad ? '#ff8a72' : chosen > 0.55 ? mint : '#657893'
    flow(677, 558, 1115, y, c, chosen > 0.55 ? 19 : 6)
    box(1115, y - 104, 679, 208, 28, card, c, chosen > 0.55 || bad ? 5 : 2)
    text('示例节点 0' + (j + 1), 1160, y - 32, 49)
    text(
      fail
        ? bad
          ? '健康检查失败'
          : j
            ? sw > 0.55
              ? '已切换'
              : '备用'
            : '使用中'
        : j
          ? '合格候选'
          : sw > 0.55
            ? '自动选中'
            : '合格候选',
      1160,
      y + 45,
      38,
      c === '#657893' ? gray : c,
      600,
    )
    text(
      fail ? '顺位 ' + (j + 1) : j ? '125 ms' : '36 ms',
      1742,
      y,
      49,
      c === '#657893' ? gray : c,
      800,
      'right',
    )
  }
  box(x, 418, 552, 275, 32, card, line)
  center(fail ? 'Gemini' : 'ChatGPT', 400, 528, 74, fg, 800)
  center(fail ? '线路健康检查' : '普通 AI 策略组', 400, 613, 39, gray, 500)
  if (fail) center('检查线路连通性，不检测聊天结果', 960, 871, 36, gray, 500)
}
function checks() {
  heading('Gemini 节点检测', '匿名页面检测  /  不发送模型请求')
  let a = age(11),
    b = age(12)
  for (let j = 0; j < 3; j++) {
    let x = 125 + 568 * j,
      p = ease((a - 1.22 - j * 0.96) / 0.54)
    box(x, 340, 533, 255, 28, card, p > 0.6 ? mint : line, 3)
    center(['应用页', '登录入口', '静态资源'][j], x + 266, 434, 58)
    center(p > 0.6 ? '检查通过' : '等待检查', x + 266, 525, 39, p > 0.6 ? mint : gray, 600)
  }
  let rounds = [3.34, 4.24, 5.24]
  for (let j = 0; j < 3; j++) {
    let x = 130 + 409 * j,
      p = ease((a - rounds[j]) / 0.57)
    box(x, 708, 355, 20, 10, line)
    if (p > 0) box(x, 708, 355 * p, 20, 10, mint)
    center('第 ' + (j + 1) + ' 轮', x + 177, 792, 43, p === 1 ? mint : gray)
  }
  enter(b - 0.54, () => {
    box(1392, 678, 400, 156, 27, mint)
    center('成功入选', 1592, 756, 56, navy, 800)
  })
}
function boundary() {
  center('匿名页面检测', 960, 334, 76, mint, 800)
  center('不保证模型实际可用', 960, 522, 117, fg, 900)
  center('不调用模型   /   不验证账号权限   /   不测试聊天质量', 960, 725, 46, gray, 500)
}
function draw(n) {
  frame = n
  t = n / fps
  i = seq.findIndex((s) => n < s.end)
  local = age(i)
  base()
  const map = [
    intro,
    intro,
    brand,
    brand,
    ledger,
    ledger,
    detail,
    detail,
    question,
    routes,
    routes,
    checks,
    checks,
    routes,
    boundary,
    brand,
    brand,
  ]
  const a = i === 0 || map[i - 1] === map[i] ? 1 : ease(local / 0.3)
  g.save()
  g.translate((1 - a) * 64, 0)
  map[i]()
  g.restore()
  let sub = seq[i].text
  g.font = '700 54px "Noto Sans SC"'
  let w = Math.min(1630, g.measureText(sub).width + 95)
  box((W - w) / 2, 920, w, 100, 22, dark ? '#f6f8ff' : ink)
  center(sub, 960, 970, 54, dark ? navy : '#fff', 700, w - 74)
}
async function main() {
  logo = await loadImage('./tray.svg')
  if (process.argv[2] === 'cover') {
    i = 1
    frame = 180
    t = 6
    base()
    g.fillStyle = bg
    g.fillRect(0, 0, W, H)
    cat(340, 144, 86)
    text('Clash AI Route', 406, 144, 56, ink, 800)
    text('模拟数据', 1605, 144, 38, muted, 500, 'right')
    text('用上 AI 后', 301, 345, 114, ink, 900)
    text('流量去哪了？', 291, 543, 155, orange, 900)
    text('查应用流量   /   自动选路', 305, 768, 63, ink, 800)
    dot(1415, 505, 229, '#FBE3AD')
    cat(1415, 504, 372)
    box(304, 895, 790, 9, 4, orange)
    fs.writeFileSync('out/cover.jpg', cv.toBuffer('image/jpeg', 94))
    return
  }
  if (!render) {
    const sheet = createCanvas(1920, Math.ceil(seq.length / 3) * 360),
      c = sheet.getContext('2d')
    for (let [j, m] of seq.entries()) {
      draw(m.end - 10)
      c.drawImage(cv, (j % 3) * 640, Math.floor(j / 3) * 360, 640, 360)
    }
    fs.writeFileSync('out/story.jpg', sheet.toBuffer('image/jpeg', 92))
    return
  }
  const ffmpeg = require.resolve('@ffmpeg-installer/win32-x64/ffmpeg.exe')
  const ff = spawn(
    ffmpeg,
    [
      '-hide_banner',
      '-loglevel',
      'error',
      '-y',
      '-f',
      'rawvideo',
      '-pix_fmt',
      'rgba',
      '-s',
      W + 'x' + H,
      '-r',
      String(fps),
      '-i',
      'pipe:0',
      '-f',
      's16le',
      '-ar',
      '22050',
      '-ac',
      '1',
      '-i',
      'out/speech.pcm',
      '-c:v',
      'libx264',
      '-threads',
      '6',
      '-preset',
      'veryfast',
      '-crf',
      '16',
      '-pix_fmt',
      'yuv420p',
      '-vf',
      'scale=out_color_matrix=bt709',
      '-colorspace',
      'bt709',
      '-color_primaries',
      'bt709',
      '-color_trc',
      'bt709',
      '-c:a',
      'aac',
      '-ar',
      '48000',
      '-b:a',
      '128k',
      '-af',
      'highpass=f=65,loudnorm=I=-16:TP=-1.5:LRA=9',
      '-movflags',
      '+faststart',
      'out/Clash-AI-Route.mp4',
    ],
    { windowsHide: true, stdio: ['pipe', 'inherit', 'inherit'] },
  )
  const closed = once(ff, 'close')
  for (let j = 0; j < N; j++) {
    draw(j)
    if (!ff.stdin.write(cv.data())) await once(ff.stdin, 'drain')
    if (j % 300 === 0) console.log(j)
  }
  ff.stdin.end()
  const [code, signal] = await closed
  if (code !== 0) throw Error('FFmpeg: ' + (signal || code))
}
main().catch((e) => {
  console.error(e)
  process.exit(1)
})
