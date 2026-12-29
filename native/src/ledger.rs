//! SQLite 由宿主持有。写入和事务共用一个连接，排行读取使用单独的只读游标。
//! 每次只向规则层交一小批记录，防止查看长区间时保留全部原始数据。
use anyhow::{anyhow, bail, Result};
use rusqlite::{
    params_from_iter,
    types::{Value as SqlValue, ValueRef},
    Connection, OpenFlags, Row,
};
use serde_json::{json, Value};
use std::{
    collections::HashMap,
    sync::mpsc::{sync_channel, Receiver},
    thread,
};

#[derive(Default)]
pub struct Ledger {
    next: u32,
    dbs: HashMap<u32, Connection>,
    cursors: HashMap<u32, Receiver<Result<Value>>>,
}

fn convert(row: &Row, arrays: bool) -> Result<Value> {
    let mut result = if arrays { json!([]) } else { json!({}) };
    let stmt = row.as_ref();
    for i in 0..stmt.column_count() {
        let v = match row.get_ref(i)? {
            ValueRef::Null => Value::Null,
            ValueRef::Real(n) => json!(n),
            ValueRef::Integer(n) => json!(n),
            ValueRef::Text(s) => json!(std::str::from_utf8(s)?),
            _ => bail!("unsupported column"),
        };
        if let Some(arr) = result.as_array_mut() {
            arr.push(v)
        } else {
            result[stmt.column_name(i)?] = v
        }
    }
    Ok(result)
}
fn params(args: &Value) -> Result<Vec<SqlValue>> {
    args.as_array()
        .ok_or_else(|| anyhow!("params"))?
        .iter()
        .map(|v| {
            Ok(match v {
                Value::String(s) => SqlValue::Text(s.clone()),
                Value::Null => SqlValue::Null,
                Value::Number(n) => {
                    if let Some(i) = n.as_i64() {
                        SqlValue::Integer(i)
                    } else {
                        SqlValue::Real(n.as_f64().unwrap())
                    }
                }
                _ => bail!("invalid parameter"),
            })
        })
        .collect()
}

impl Ledger {
    pub fn call(&mut self, op: &str, args: &Value) -> Result<Value> {
        let id = args[0].as_u64().unwrap_or(0) as u32;
        let sql = args[1].as_str().unwrap_or_default();
        match op {
            "open" => {
                let db = Connection::open(args[0].as_str().unwrap_or_default())?;
                self.next += 1;
                self.dbs.insert(self.next, db);
                return Ok(json!(self.next));
            }
            "close" => {
                self.dbs.remove(&id);
                return Ok(Value::Null);
            }
            "end_cursor" => {
                self.cursors.remove(&id);
                return Ok(Value::Null);
            }
            "fetch" => {
                return self
                    .cursors
                    .get(&id)
                    .ok_or_else(|| anyhow!("cursor"))?
                    .recv()?
            }
            _ => {}
        }
        let db = self.dbs.get(&id).ok_or_else(|| anyhow!("not open"))?;
        if op == "exec" {
            db.execute_batch(sql)?;
            return Ok(Value::Null);
        }
        let values = params(&args[2])?;
        if op == "cursor" {
            let file = db.path().ok_or_else(|| anyhow!("db path"))?.to_owned();
            let sql = sql.to_owned();
            let arrays = args[3] == true;
            let (tx, rx) = sync_channel(1);
            thread::spawn(move || {
                let read = || -> Result<()> {
                    let db = Connection::open_with_flags(file, OpenFlags::SQLITE_OPEN_READ_ONLY)?;
                    let mut stmt = db.prepare(&sql)?;
                    let mut rows = stmt.query(params_from_iter(values))?;
                    loop {
                        let mut batch = Vec::with_capacity(256);
                        while batch.len() < 256 {
                            let Some(row) = rows.next()? else { break };
                            batch.push(convert(row, arrays)?);
                        }
                        let end = batch.is_empty();
                        if tx.send(Ok(Value::Array(batch))).is_err() || end {
                            break;
                        }
                    }
                    Ok(())
                };
                if let Err(e) = read() {
                    let _ = tx.send(Err(e));
                }
            });
            self.next += 1;
            self.cursors.insert(self.next, rx);
            return Ok(json!(self.next));
        }
        let mut stmt = db.prepare_cached(sql)?;
        if op == "run" {
            stmt.execute(params_from_iter(values))?;
            return Ok(Value::Null);
        }
        let mut rows = stmt.query(params_from_iter(values))?;
        let mut list = vec![];
        while let Some(row) = rows.next()? {
            let value = convert(row, false)?;
            if op == "get" {
                return Ok(value);
            }
            list.push(value);
        }
        Ok(if op == "get" {
            Value::Null
        } else {
            Value::Array(list)
        })
    }
}
