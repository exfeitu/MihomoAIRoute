//! 一个线程独占策略上下文和账本。网络线程只返回结果，不跨线程使用 JS 对象。
use crate::{
    host::{self, Host},
    net::Network,
};
use anyhow::{anyhow, Result};
use rquickjs::{function::Func, CatchResultExt, Context, Function, Runtime};
use std::{
    cell::RefCell,
    sync::{mpsc::*, Arc},
    thread,
    time::Duration,
};
pub type Event = (u32, Option<String>);
pub fn run(
    args: &[String],
    parent: u32,
    tx: Sender<Event>,
    rx: Receiver<Event>,
    output: impl Fn(String) + 'static,
) -> Result<i32> {
    let net = Arc::new(Network::default());
    let host = RefCell::new(Host {
        info: host::info(args, parent)?,
        net: net.clone(),
        db: Default::default(),
    });
    let rt = Runtime::new()?;
    rt.set_max_stack_size(4 * 1024 * 1024);
    let ctx = Context::full(&rt)?;
    ctx.with(|c| -> Result<i32> {
        let g = c.globals();
        g.set(
            "hostCall",
            Func::from(move |op: String, raw: String| {
                host::reply(host.borrow_mut().call(&op, &raw))
            }),
        )?;
        g.set("hostOutput", Func::from(output))?;
        g.set(
            "hostTask",
            Func::from(move |id: u32, op: String, raw: String| {
                let net = net.clone();
                let tx = tx.clone();
                thread::spawn(move || {
                    let r = serde_json::from_str(&raw)
                        .map_err(Into::into)
                        .and_then(|a| net.task(&op, &a));
                    let _ = tx.send((id, Some(host::reply(r))));
                });
            }),
        )?;
        macro_rules! js {
            ($x:expr) => {
                $x.catch(&c).map_err(|e| anyhow!("{e}"))?
            };
        }
        js!(c.eval::<(), _>(include_str!("../../build/native/rules.js")));
        let step: Function = g.get("step")?;
        let receive: Function = g.get("receive")?;
        loop {
            c.drain_jobs().map_err(|_| anyhow!("job"))?;
            let wait: i32 = js!(step.call(()));
            if wait < 0 {
                return Ok(-1 - wait);
            }
            if wait == 0 {
                continue;
            }
            c.drain_jobs().map_err(|_| anyhow!("job"))?;
            match rx.recv_timeout(Duration::from_millis(wait as u64)) {
                Ok((id, v)) => js!(receive.call::<_, ()>((id, v))),
                Err(RecvTimeoutError::Timeout) => {}
                Err(_) => return Ok(1),
            }
        }
    })
}
