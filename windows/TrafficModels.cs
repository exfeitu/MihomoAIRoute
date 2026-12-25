// 后台返回的流量数据结构。字段名与 src/meter.js、meter_db.js 和 meter_alerts.js 保持一致。
// MeterStatus 供托盘显示当前速率，MeterReport 供流量页显示所选范围的明细。
// d / u 为下载 / 上传字节数，ts、step 均以秒计，bill 是按节点倍率估算的流量。
internal sealed class MeterSummary {
    public long proxyD, proxyU, proxyTotal, billTotal, directTotal, unassignedTotal;
}

internal sealed class MeterBudget {
    public string name, billingMode, expireDate, exhaustDate, deadlineDate;
    public bool active, expired, stale, usageKnown, localOnly, deadlineIsExpiry;
    public int sampleDays;
    public long usedBytes, totalBytes, providerTotalBytes, remainingBytes;
    public long localCycleBytes, localCycleBillBytes, dailyAvgBytes, dailyAllowanceBytes;
    public double percent;
    public int resetDay, remainingDays;
    public double customBudgetGB;
    public long expireSec, updatedSec;
}

internal sealed class MeterStatus {
    public string status, sub;
    public bool paused;
    public long downSpeed, upSpeed, updatedAt;
    public MeterSummary today;
    public MeterBudget activeBudget;
    public MeterBudget[] budgets;
}

internal sealed class MeterTrendBin {
    public string label;
    public long ts, d, u;
}

internal sealed class MeterRankItem {
    public string name, raw;
    public long d, u, total, bill;
    public double mult, share;
}

internal sealed class MeterReport {
    public long since, filteredTotal, downSpeed, upSpeed;
    public int step;
    public string activeSub, status;
    public bool paused;
    public MeterSummary summary;
    public MeterTrendBin[] trend;
    public MeterRankItem[] rankings;
    public MeterBudget[] budgets;
    public string[] subscriptions;
    public MeterSettings settings;
}

internal sealed class MeterAlert {
    public string key, level, title, body;
}
