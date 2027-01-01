// 流量消息在这里进出。cmd 表示请求，type 表示回复，reqId 把一次请求与回复配对。
// 两边都能发起请求：界面查报表，后台查端口。消息的另一端见 windows/Tray.Engine.cs。
const fs = require("node:fs");
const { TrafficMeter } = require("./meter");

function connectMeter(opts, send, onActivity) {
  // Node 发出 resolve_ports，Windows 回传 ports_resolved。慢响应不能拖住后续采样。
  let nextPortReq = 1;
  const portWaiters = new Map();
  const resolvePorts = (payload) =>
    new Promise((resolve) => {
      const reqId = nextPortReq++;
      const timer = setTimeout(() => {
        portWaiters.delete(reqId);
        resolve(null);
      }, 250);
      portWaiters.set(reqId, (res) => {
        clearTimeout(timer);
        resolve(res);
      });
      send({
        type: "resolve_ports",
        reqId,
        tcp: payload.tcp,
        udp: payload.udp,
      });
    });

  const meter = new TrafficMeter({
    onActivity,
    home: opts.home,
    party: opts.party,
    emit: send,
    resolvePorts: globalThis.routeNative?.resolvePorts || resolvePorts,
  });
  meter.start();

  function handle(msg) {
    if (msg.cmd === "ports_resolved" && portWaiters.has(msg.reqId)) {
      const fn = portWaiters.get(msg.reqId);
      portWaiters.delete(msg.reqId);
      fn(msg);
      return;
    }
    if (msg.cmd === "meter_view") {
      meter.setViewing(msg.active === true);
      return;
    }
    if (msg.cmd === "meter_query") {
      const data = meter.query(msg.params || {});
      send({ type: "meter_report", reqId: msg.reqId, data });
      return;
    }
    if (msg.cmd === "meter_export_csv") {
      try {
        const csv = meter.exportCsv(msg.params || {});
        fs.writeFileSync(msg.path, csv, "utf8");
        send({
          type: "meter_csv",
          reqId: msg.reqId,
          ok: true,
          path: msg.path,
        });
      } catch (err) {
        send({
          type: "meter_csv",
          reqId: msg.reqId,
          ok: false,
          error: err.message,
        });
      }
      return;
    }
    if (msg.cmd === "meter_settings_get") {
      send({
        type: "meter_settings",
        reqId: msg.reqId,
        settings: meter.settings,
      });
      return;
    }
    if (msg.cmd === "meter_settings_set") {
      const saved = meter.updateSettings(msg.settings || {});
      send({ type: "meter_settings", reqId: msg.reqId, settings: saved });
      return;
    }
  }

  return { meter, handle };
}

module.exports = { connectMeter };
