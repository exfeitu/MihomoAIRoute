//! 用控制台子系统保留旧命令的输出和退出码，托盘用 CREATE_NO_WINDOW 启动。
mod host;
mod ledger;
mod net;
mod runtime;
use std::{
    env,
    io::{self, BufRead, Write},
    sync::mpsc,
    thread,
};
fn print_line(line: String) {
    let mut out = io::stdout().lock();
    let _ = writeln!(out, "{line}");
    let _ = out.flush();
}
fn main() {
    let mut args: Vec<String> = env::args().skip(1).collect();
    let mut parent = 0;
    if args.first().is_some_and(|s| s == "--no-warnings") {
        args.remove(0);
    }
    if args.first().is_some_and(|s| {
        std::path::Path::new(s)
            .file_name()
            .is_some_and(|f| f == "engine.cjs")
    }) {
        args[0] = "--engine".into();
    }
    match args.first().map(String::as_str) {
        Some("--guard") if args.len() == 3 => {
            parent = args[1].parse().unwrap_or(0);
            args = vec!["local-guard".into(), args.remove(2)]
        }
        Some("--engine") => {
            args.remove(0);
        }
        _ => return,
    }
    let (tx, rx) = mpsc::channel();
    if args.first().is_some_and(|s| s == "watch") {
        let input = tx.clone();
        thread::spawn(move || {
            for line in io::stdin().lock().lines().map_while(Result::ok) {
                if input.send((0, Some(line))).is_err() {
                    return;
                }
            }
            let _ = input.send((0, None));
        });
    }
    let result = thread::Builder::new()
        .stack_size(8 * 1024 * 1024)
        .spawn(move || runtime::run(&args, parent, tx, rx, print_line))
        .unwrap()
        .join();
    let code = match result {
        Ok(Ok(v)) => v,
        Ok(Err(e)) => {
            if cfg!(debug_assertions) {
                print_line(format!("{e}"))
            }
            1
        }
        _ => 1,
    };
    std::process::exit(code)
}

mod ports;
mod probe;
#[cfg(test)]
mod tests;
