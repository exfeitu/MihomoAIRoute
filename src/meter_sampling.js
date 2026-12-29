// 比最长的 5 秒采样间隔多留出内核响应时间，休眠后的长空档不算有效采集时长。
const MAX_GAP_SEC = 15;

// 0 表示自适应。固定档和 Windows 设置中的下拉选项一致。
function sanitizeInterval(ms) {
  return Number.isInteger(ms) && ms >= 500 && ms <= 5000 && ms % 500 === 0
    ? ms
    : 0;
}

// 连续低流量才降频，一次活跃采样就能恢复。以实际经过时间计算，
// 不按采样轮数计时，避免切到慢档后等待时间也跟着变长。
class SamplingPace {
  constructor() {
    this.viewing = false;
    this.reset();
  }

  reset() {
    this.quietSince = null;
    this.idleSince = null;
    this.backgroundMs = 1000;
  }

  observe(nowSec, elapsed, bytes) {
    if (!(elapsed > 0) || elapsed > MAX_GAP_SEC || bytes === null) {
      this.reset();
      return;
    }
    const start = nowSec - elapsed;
    if (bytes > 4096 * elapsed) this.quietSince = null;
    else this.quietSince ??= start;
    if (bytes > 0) this.idleSince = null;
    else this.idleSince ??= start;

    if (this.idleSince !== null && nowSec - this.idleSince >= 60)
      this.backgroundMs = 5000;
    else if (this.quietSince !== null && nowSec - this.quietSince >= 30)
      this.backgroundMs = 3000;
    else this.backgroundMs = 1000;
  }

  delay(fixedMs) {
    return fixedMs || (this.viewing ? 500 : this.backgroundMs);
  }
}

module.exports = { SamplingPace, sanitizeInterval, MAX_GAP_SEC };
