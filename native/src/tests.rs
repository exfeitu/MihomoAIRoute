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
    let conf = json!({"mode":"rule","log-level":"info","allow-lan":false,
 "proxies":[{"name":"probe0","type":"http","server":"127.0.0.1","port":upstream.local_addr().unwrap().port()}],
 "listeners":[{"name":"local-probe0","port":port,"type":"mixed","listen":"127.0.0.1","proxy":"probe0"}],
 "rules":["MATCH,REJECT"]});
    let mut iso = Isolation::start(&json!([core, conf.to_string(), [port]])).unwrap();
    let q = json!([port, "probe0", "https://probe.invalid/"]);
    assert_eq!(iso.count(&q).unwrap(), 0);
    assert!(iso
        .count(&json!([port, "probe1", "https://probe.invalid/"]))
        .is_err());
    thread::spawn(move || {
        if let Ok((mut c, _)) = upstream.accept() {
            let _ = c.write_all(b"HTTP/1.1 200 OK\r\n\r\n");
            thread::sleep(Duration::from_secs(1));
        }
    });
    let mut client = TcpStream::connect(("127.0.0.1", port)).unwrap();
    client
        .write_all(b"CONNECT probe.invalid:443 HTTP/1.1\r\nHost: probe.invalid:443\r\n\r\n")
        .unwrap();
    for _ in 0..40 {
        thread::sleep(Duration::from_millis(50));
        if iso.count(&q).unwrap() > 0 {
            break;
        }
    }
    assert!(iso.count(&q).unwrap() > 0);
    drop(client);
    drop(iso);
    assert!(TcpStream::connect(("127.0.0.1", port)).is_err());
    fs::remove_dir(home).unwrap();
}
