const test = require("node:test");
const assert = require("node:assert/strict");

test("流量报表与端口查询各自按 reqId 配对，超时回复不影响下一轮", async (t) => {
  // 用内存里的假账本替代真实采集，时钟也由测试推进。
  const sent = [];
  let resolvePorts;
  t.mock.method(require("../src/meter"), "TrafficMeter", function (opts) {
    resolvePorts = opts.resolvePorts;
    return {
      start() {},
      query: (params) => ({ name: params.sub }),
    };
  });
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const { connectMeter } = require("../src/meter_ipc");
  const { handle } = connectMeter({}, (msg) => sent.push(msg));

  const first = resolvePorts({ tcp: [8001], udp: [] });
  const second = resolvePorts({ tcp: [8002], udp: [] });
  const [a, b] = sent;
  assert.equal(a.type, "resolve_ports");
  assert.notEqual(a.reqId, b.reqId);

  // 界面也能发起请求。即使两边恰好用了相同的编号，也要根据消息类型分开处理。
  handle({ cmd: "meter_query", reqId: a.reqId, params: { sub: "示例订阅" } });
  assert.deepEqual(sent[2], {
    type: "meter_report",
    reqId: a.reqId,
    data: { name: "示例订阅" },
  });

  const reply = { cmd: "ports_resolved", reqId: b.reqId, tcp: { 8002: "B" } };
  handle(reply);
  assert.deepEqual(await second, reply);
  t.mock.timers.tick(250);
  assert.equal(await first, null);

  const third = resolvePorts({ tcp: [8003], udp: [] });
  handle({ cmd: "ports_resolved", reqId: a.reqId, tcp: { 8001: "A" } });
  handle({ cmd: "ports_resolved", reqId: sent[3].reqId, tcp: { 8003: "C" } });
  assert.deepEqual((await third).tcp, { 8003: "C" });
});
