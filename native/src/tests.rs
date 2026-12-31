use crate::{net::Network, ports, probe::Isolation};
use serde_json::json;
use std::{
    env, fs,
    io::Write,
    net::{TcpListener, TcpStream, UdpSocket},
    thread,
    time::Duration,
};

#[test]
fn port_owners_match_current_program() {
    let listen = TcpListener::bind("127.0.0.1:0").unwrap();
    let tcp = TcpStream::connect(listen.local_addr().unwrap()).unwrap();
    let udp = UdpSocket::bind("127.0.0.1:0").unwrap();
    let src = tcp.local_addr().unwrap().port();
    let dst = listen.local_addr().unwrap().port();
    let user = udp.local_addr().unwrap().port();
    let data = ports::resolve(&json!({"tcp":[[src,dst]],"udp":[user]})).unwrap();
    let exe = env::current_exe().unwrap();
    assert_eq!(data["tcp"][format!("{src}:{dst}")], json!(exe));
    assert_eq!(data["udp"][user.to_string()], json!(exe));
}

#[test]
fn reject_unrelated_pipe_and_path() {
    let n = Network::default();
    for args in [
        json!(["unrelated", "/connections"]),
        json!([r"\\.\pipe\MihomoParty\mihomo-fixture-1", "/other"]),
    ] {
        assert!(n.task("request", &args).is_err());
    }
}

#[test]
fn isolated_listener_proves_route_and_releases_port() {
    let Ok(core) = env::var("ROUTE_TEST_CORE") else {
        return;
    };
    let home = env::temp_dir().join(crate::host::id().unwrap());
    fs::create_dir(&home).unwrap();
    env::set_var("MIHOMO_AI_ROUTE_HOME", &home);
    let n = Network::default();
    let port = n.sync("ports", &json!([1])).unwrap()[0].as_u64().unwrap() as u16;
    // 发往本地假代理。目标域名永远不会解析或访问公网。
    let upstream = TcpListener::bind("127.0.0.1:0").unwrap();
    let mut conf = json!({"mode":"rule","log-level":"info","allow-lan":false,
 "proxies":[{"name":"probe0","type":"http","server":"127.0.0.1","port":upstream.local_addr().unwrap().port()}],
 "listeners":[{"name":"local-probe0","port":port,"type":"mixed","listen":"127.0.0.1","proxy":"probe0"}],
 "rules":["MATCH,REJECT"]});
    let mut iso = Isolation::start(&json!([core, conf.to_string(), [port]])).unwrap();
    let q = json!([port, "probe0", "https://probe.invalid/"]);
    assert_eq!(iso.count(&q).unwrap(), 0);
    assert!(iso
        .count(&json!([port, "probe1", "https://probe.invalid/"]))
        .is_err());
    // 每轮独占一个假代理，先读完请求再回应，结束监听后才启动下一轮。
    fn accept_connect(listener: TcpListener, expected: &str) -> TcpStream {
        use std::io::Read;
        let (mut c, _) = listener.accept().unwrap();
        c.set_read_timeout(Some(Duration::from_secs(15))).unwrap();
        let mut header = Vec::new();
        while !header.ends_with(b"\r\n\r\n") && header.len() < 8192 {
            let mut byte = [0];
            c.read_exact(&mut byte).unwrap();
            header.push(byte[0]);
        }
        assert!(header.starts_with(format!("CONNECT {expected}:443 ").as_bytes()));
        c.write_all(b"HTTP/1.1 200 OK\r\n\r\n").unwrap();
        c
    }
    let first = thread::spawn(move || {
        let _stream = accept_connect(upstream, "probe.invalid");
        thread::sleep(Duration::from_secs(1));
    });
    let mut client = TcpStream::connect(("127.0.0.1", port)).unwrap();
    client
        .write_all(b"CONNECT probe.invalid:443 HTTP/1.1\r\nHost: probe.invalid:443\r\n\r\n")
        .unwrap();
    for _ in 0..160 {
        thread::sleep(Duration::from_millis(50));
        if iso.count(&q).unwrap() > 0 {
            break;
        }
    }
    assert!(iso.count(&q).unwrap() > 0);
    drop(client);
    drop(iso);
    first.join().unwrap();
    assert!(TcpStream::connect(("127.0.0.1", port)).is_err());
    // 新建一次隔离实例，真实走 CONNECT、ClientHello 和 Windows 读超时。
    // 假代理不返回 ServerHello，也不连接 Google。
    let silent = TcpListener::bind("127.0.0.1:0").unwrap();
    let port = n.sync("ports", &json!([1])).unwrap()[0].as_u64().unwrap() as u16;
    conf["listeners"][0]["port"] = json!(port);
    conf["proxies"][0]["port"] = json!(silent.local_addr().unwrap().port());
    n.task("isolate", &json!([core, conf.to_string(), [port]]))
        .unwrap();
    let peer = thread::spawn(move || {
        use std::io::Read;
        let mut c = accept_connect(silent, "oauth2.googleapis.com");
        let mut hello = [0; 3];
        c.read_exact(&mut hello).unwrap();
        assert_eq!(hello[0], 22);
        thread::sleep(Duration::from_secs(9));
    });
    let result = n
        .task(
            "probe_tls",
            &json!([port, "probe0", "https://oauth2.googleapis.com/"]),
        )
        .unwrap();
    n.sync("stop_isolation", &json!([])).unwrap();
    assert_eq!(result, json!({"ok":false,"timeout":true}));
    peer.join().unwrap();
    assert!(TcpStream::connect(("127.0.0.1", port)).is_err());
    fs::remove_dir(home).unwrap();
}
