//! 保留八文件清单和 0.8.x 的事务日志。校验结束前不停止托盘，停机后不能中途取消。
use super::*;
use anyhow::Context;
use sha2::{Digest, Sha256};
use std::{
    io::{Cursor, Read},
    ptr::{null, null_mut},
    sync::atomic::{AtomicBool, Ordering},
};
use windows_sys::Win32::Storage::FileSystem::*;
pub static CANCEL: AtomicBool = AtomicBool::new(false);
const RELEASES: &str = "https://github.com/exfeitu/MihomoAIRoute/releases/";
const FILES: [&str; 8] = [
    "MihomoAIRoute.exe",
    "airoute.exe",
    "engine.cjs",
    "node.exe",
    "LICENSE.txt",
    "node-LICENSE.txt",
    "yaml-LICENSE.txt",
    "README.md",
];
pub fn hash(bytes: &[u8]) -> String {
    format!("{:x}", Sha256::digest(bytes))
}
fn digest(p: &Path) -> Result<V> {
    if !p.try_exists()? {
        return Ok(V::Null);
    }
    let mut h = Sha256::new();
    std::io::copy(&mut fs::File::open(p)?, &mut h)?;
    // 0.8.x 的 BitConverter.ToString 以连字符分隔大写字节，恢复日志必须双向兼容。
    Ok(json!(h
        .finalize()
        .iter()
        .map(|b| format!("{b:02X}"))
        .collect::<Vec<_>>()
        .join("-")))
}
fn snapshot(dir: &Path) -> Result<Vec<V>> {
    FILES.iter().map(|s| digest(&dir.join(s))).collect()
}
pub fn newer(a: &str, b: &str) -> Result<bool> {
    Ok(version(a)? > version(b)?)
}
fn version(s: &str) -> Result<[u32; 3]> {
    let v = s
        .split('.')
        .map(str::parse::<u32>)
        .collect::<std::result::Result<Vec<_>, _>>()?;
    ensure!(
        v.len() == 3 && v.iter().all(|n| *n <= 65534) && s == format!("{}.{}.{}", v[0], v[1], v[2]),
        "无效正式版号"
    );
    Ok([v[0], v[1], v[2]])
}
fn attr(path: &Path) -> Result<String> {
    unsafe {
        let name = wide(&path.to_string_lossy());
        let n = GetFileVersionInfoSizeW(name.as_ptr(), null_mut());
        ensure!(n > 0, "找不到安装文件的版本信息");
        let mut buf = vec![0u8; n as usize];
        ensure!(GetFileVersionInfoW(name.as_ptr(), 0, n, buf.as_mut_ptr().cast()) != 0);
        let field = |s: &str| -> Result<(*mut u16, usize)> {
            let mut p = null_mut();
            let mut len = 0;
            ensure!(VerQueryValueW(buf.as_ptr().cast(), wide(s).as_ptr(), &mut p, &mut len) != 0);
            Ok((p as _, len as usize))
        };
        let (trans, size) = field(r"\VarFileInfo\Translation")?;
        ensure!(size >= 4);
        let prefix = format!(r"\StringFileInfo\{:04x}{:04x}\", *trans, *trans.add(1));
        let read = |k: &str| -> Result<String> {
            let (p, n) = field(&(prefix.clone() + k))?;
            Ok(unwide(std::slice::from_raw_parts(p, n)))
        };
        ensure!(
            matches!(
                read("ProductName")?.as_str(),
                "Mihomo AI Route" | "Clash AI Route"
            ),
            "产品名称不匹配"
        );
        let v = read("ProductVersion")?;
        version(&v)?;
        Ok(v)
    }
}
pub fn installed(dir: &Path) -> Result<String> {
    let current = attr(&dir.join(FILES[0]))?;
    ensure!(
        attr(&dir.join(FILES[1]))? == current,
        "主程序与命令行版本不一致"
    );
    Ok(current)
}
fn check_cancel() -> Result<()> {
    ensure!(!CANCEL.load(Ordering::Relaxed), "已取消");
    Ok(())
}
fn allowed(url: &str) -> bool {
    url.strip_prefix("https://")
        .and_then(|s| s.split_once('/'))
        .is_some_and(|(host, _)| {
            matches!(
                host,
                "github.com"
                    | "release-assets.githubusercontent.com"
                    | "objects.githubusercontent.com"
            )
        })
        && !url.contains(['\r', '\n', '\\', ' '])
}
// 每次只允许一次 HTTPS 请求，检查下一跳来源再连接。系统 curl 与检测程序共用系统信任链。
fn download(mut url: String, limit: usize, head: bool, report: &dyn Fn(&str)) -> Result<Vec<u8>> {
    for _ in 0..5 {
        check_cancel()?;
        ensure!(allowed(&url), "更新地址不属于 GitHub");
        let bin = PathBuf::from(env::var_os("SystemRoot").unwrap()).join("System32/curl.exe");
        let mut cmd = hidden(bin);
        cmd.args([
            "-q",
            "--silent",
            "--globoff",
            "--proto",
            "=https",
            "--max-time",
            "120",
            "--connect-timeout",
            "20",
            "--max-filesize",
            &limit.to_string(),
            "-A",
            "MihomoAIRoute-Updater",
            "--write-out",
            "\n%{http_code}\n%{redirect_url}",
        ]);
        if head {
            cmd.arg("--head");
        }
        let mut child = cmd
            .arg(&url)
            .stdout(Stdio::piped())
            .stderr(Stdio::null())
            .spawn()?;
        let mut stream = child.stdout.take().unwrap();
        let (tx, rx) = std::sync::mpsc::sync_channel(4);
        thread::spawn(move || loop {
            let mut chunk = vec![0; 65536];
            let Ok(n) = stream.read(&mut chunk) else {
                break;
            };
            if n == 0 {
                break;
            }
            chunk.truncate(n);
            if tx.send(chunk).is_err() {
                break;
            }
        });
        let mut data = Vec::new();
        let mut progress = 0;
        loop {
            if CANCEL.load(Ordering::Relaxed) || data.len() > limit + 16384 {
                let _ = child.kill();
                let _ = child.wait();
                bail!("已取消或下载超出大小限制")
            }
            match rx.recv_timeout(Duration::from_millis(100)) {
                Ok(chunk) => data.extend(chunk),
                Err(std::sync::mpsc::RecvTimeoutError::Timeout) => continue,
                Err(_) => break,
            }
            if data.len() / 524288 > progress {
                progress = data.len() / 524288;
                report(&format!("正在下载 · {:.1} MiB", progress as f64 / 2.))
            }
        }
        ensure!(
            child.wait()?.success(),
            "无法从 GitHub 获取更新，请检查网络或稍后重试"
        );
        let mut fields = data.rsplitn(3, |&b| b == b'\n');
        let next = std::str::from_utf8(fields.next().unwrap())?;
        let code = std::str::from_utf8(fields.next().context("未返回状态码")?)?.parse::<u16>()?;
        let body = fields.next().context("下载不完整")?;
        if (300..400).contains(&code) && allowed(next) {
            if head {
                return Ok(next.as_bytes().to_vec());
            }
            url = next.into();
            continue;
        }
        ensure!(
            code == 200 && !head && !body.is_empty() && body.len() <= limit,
            "更新服务器返回 {code}"
        );
        return Ok(body.to_owned());
    }
    bail!("重定向次数过多")
}
pub fn latest() -> Result<String> {
    let redirect = String::from_utf8(download(format!("{RELEASES}latest"), 32768, true, &|_| {})?)?;
    let v = redirect
        .strip_prefix(&format!("{RELEASES}tag/v"))
        .context("无法识别的正式版本")?;
    version(v)?;
    Ok(v.into())
}
fn archive(v: &str) -> String {
    format!("MihomoAIRoute-v{v}-win-x64.zip")
}
fn extract(bytes: &[u8], sums: &str, dir: &Path, v: &str) -> Result<()> {
    let expected = format!("{}  {}", hash(bytes), archive(v));
    ensure!(sums.lines().any(|l| l == expected), "SHA-256 校验失败");
    let mut zip = zip::ZipArchive::new(Cursor::new(bytes))?;
    ensure!(zip.len() == FILES.len(), "安装包文件清单不匹配");
    let mut remaining = 384u64 * 1024 * 1024;
    for name in FILES {
        let mut entry = zip.by_name(name)?;
        let size = entry.size();
        ensure!(size > 0 && size <= remaining, "解压超出限制");
        let mut out = fs::File::create_new(dir.join(name))?;
        ensure!(
            std::io::copy(&mut (&mut entry).take(size + 1), &mut out)? == size,
            "文件长度不匹配"
        );
        out.sync_all()?;
        remaining -= size;
    }
    ensure!(installed(dir)? == v, "安装包版本不匹配");
    Ok(())
}
fn marker(dir: &Path) -> PathBuf {
    dir.join("updates/pending-install.json")
}
fn replace(from: &Path, to: &Path, backup: Option<&Path>) -> Result<()> {
    if !to.try_exists()? {
        fs::rename(from, to)?;
        return Ok(());
    }
    let saved = backup.map(|x| wide(&x.to_string_lossy()));
    let ok = unsafe {
        ReplaceFileW(
            wide(&to.to_string_lossy()).as_ptr(),
            wide(&from.to_string_lossy()).as_ptr(),
            saved.as_ref().map_or(null(), |s| s.as_ptr()),
            0,
            null(),
            null(),
        )
    };
    if ok == 0 {
        return Err(std::io::Error::last_os_error().into());
    }
    Ok(())
}
fn recover(dir: &Path) -> Result<()> {
    let path = marker(dir);
    if !path.try_exists()? {
        return Ok(());
    }
    let journal: V =
        serde_json::from_str(fs::read_to_string(&path)?.trim_start_matches('\u{feff}'))?;
    let folder = txt(&journal["folder"]);
    let parts = folder.split('-').collect::<Vec<_>>();
    ensure!(
        parts.len() == 5
            && parts[0] == "backup"
            && version(parts[1]).is_ok()
            && parts[2..]
                .iter()
                .zip([8, 6, 3])
                .all(|(s, n)| s.len() == n && s.bytes().all(|b| b.is_ascii_digit())),
        "安装恢复日志异常"
    );
    let backup = dir.join("updates").join(folder);
    let before = list(&journal["before"]);
    let after = list(&journal["after"]);
    ensure!(
        before.len() == 8
            && after.len() == 8
            && after.iter().all(|v| txt(v).len() == 95
                && txt(v)
                    .split('-')
                    .all(|b| b.len() == 2 && b.bytes().all(|c| c.is_ascii_hexdigit())))
    );
    for (i, name) in FILES.iter().enumerate() {
        let cur = digest(&dir.join(name))?;
        ensure!(
            cur == before[i] || (cur == after[i] && digest(&backup.join(name))? == before[i]),
            "安装文件或备份已被更改，保留现场"
        );
    }
    for (i, name) in FILES.iter().enumerate().rev() {
        let p = dir.join(name);
        let cur = digest(&p)?;
        if cur == before[i] {
            continue;
        }
        ensure!(cur == after[i], "文件已变化，停止恢复");
        if before[i].is_null() {
            fs::remove_file(p)?
        } else {
            let tmp = backup.join(format!("restore-{i}-{}", std::process::id()));
            fs::copy(backup.join(name), &tmp)?;
            ensure!(digest(&tmp)? == before[i]);
            replace(&tmp, &p, None)?
        }
    }
    ensure!(snapshot(dir)? == before);
    fs::remove_file(path)?;
    Ok(())
}
fn ctl(dir: &Path, verb: &str) -> Result<V> {
    let mut child = hidden(dir.join("airoute.exe"))
        .current_dir(dir)
        .args([verb, "--json"])
        .stdout(Stdio::piped())
        .spawn()?;
    let out = child.stdout.take().unwrap();
    let read = thread::spawn(move || serde_json::from_reader::<_, V>(out));
    let t = Instant::now();
    while child.try_wait()?.is_none() {
        ensure!(t.elapsed().as_secs() < 75, "程序响应超时");
        thread::sleep(Duration::from_millis(50));
    }
    let v = read.join().map_err(|_| anyhow!("命令返回失败"))??;
    ensure!(
        v["error"].is_null() && child.wait()?.success(),
        "控制命令失败 {}",
        txt(&v["error"])
    );
    Ok(v)
}
fn resume(dir: &Path, old: &V, v: &str) -> Result<()> {
    if num(&old["pid"]) == 0 {
        return Ok(());
    }
    let next = ctl(dir, "start")?;
    ensure!(
        next["version"] == v && num(&next["workerPid"]) != 0,
        "新版未就绪"
    );
    if old["paused"] == true {
        ctl(dir, "pause")?;
    }
    if old["meter"] == "paused" {
        ctl(dir, "meter-pause")?;
    }
    for _ in 0..20 {
        let n = ctl(dir, "status")?;
        if n["version"] == v
            && num(&n["workerPid"]) > 0
            && (old["paused"] != true || n["paused"] == true)
            && (old["bindingCode"] != "verified"
                || old["paused"] == true
                || n["bindingCode"] == "verified")
            && (!matches!(txt(&old["meter"]), "running" | "paused") || old["meter"] == n["meter"])
        {
            if old["visible"] == true {
                ctl(dir, "show")?;
            }
            return Ok(());
        }
        thread::sleep(Duration::from_millis(500));
    }
    bail!("监测或流量采集未恢复")
}
fn stamp() -> String {
    let mut t = SYSTEMTIME::default();
    unsafe { windows_sys::Win32::System::SystemInformation::GetLocalTime(&mut t) };
    format!(
        "{:04}{:02}{:02}-{:02}{:02}{:02}-{:03}",
        t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, t.wMilliseconds
    )
}
fn apply(dir: &Path, stage: &Path, old_v: &str, new_v: &str, report: &dyn Fn(&str)) -> Result<()> {
    ensure!(
        version(new_v)? > version(old_v)? && installed(dir)? == old_v && installed(stage)? == new_v,
        "安装目录或版本已变化"
    );
    let old = ctl(dir, "status")?;
    ensure!(
        old["busy"] != true
            && !matches!(txt(&old["state"]), "starting" | "stopping")
            && !dir.join("data/pending.json").try_exists()?
            && !marker(dir).try_exists()?,
        "检测或恢复尚未完成"
    );
    let folder = format!("backup-{old_v}-{}", stamp());
    let backup = dir.join("updates").join(&folder);
    fs::create_dir(&backup)?;
    let before = snapshot(dir)?;
    let after = snapshot(stage)?;
    let journal = json!({"folder":folder,"before":before,"after":after});
    let tmp = backup.join("journal.tmp");
    let mut f = fs::File::create_new(&tmp)?;
    f.write_all(journal.to_string().as_bytes())?;
    f.sync_all()?;
    drop(f);
    check_cancel()?; // 从这里起，关闭窗口只隐藏界面，不能让更新中途停止。
    report("正在保存运行状态并退出…");
    if num(&old["pid"]) != 0 {
        ctl(dir, "stop")?;
    }
    let mut launched = false;
    let mut started = false;
    let action = (|| -> Result<()> {
        ensure!(
            !dir.join("data/running.lock").try_exists()?,
            "后台锁尚未释放"
        );
        ensure!(!marker(dir).try_exists()?);
        fs::rename(tmp, marker(dir))?;
        started = true;
        report("正在安装并校验程序文件…");
        for (i, name) in FILES.iter().enumerate() {
            let dest = dir.join(name);
            let src = stage.join(name);
            ensure!(
                digest(&dest)? == before[i] && digest(&src)? == after[i],
                "文件已被更改"
            );
            replace(&src, &dest, Some(&backup.join(name)))?;
        }
        ensure!(snapshot(dir)? == after, "安装后校验失败");
        report("正在确认监测和流量记录状态…");
        launched = true;
        resume(dir, &old, new_v)?;
        fs::remove_file(marker(dir))?;
        Ok(())
    })();
    if let Err(cause) = action {
        if launched && num(&old["pid"]) != 0 {
            ctl(dir, "stop")?;
        }
        if started {
            recover(dir).context("自动恢复未完成，请检查 updates 备份")?
        }
        resume(dir, &old, old_v)?;
        bail!("已恢复旧版。{cause}")
    }
    Ok(())
}
pub fn install(v: &str, report: &dyn Fn(&str)) -> Result<()> {
    let current = installed(root())?;
    ensure!(version(v)? > version(&current)?, "只允许安装更高版本");
    let base = format!("{RELEASES}download/v{v}/");
    let sums = String::from_utf8(download(
        format!("{base}SHA256SUMS.txt"),
        8192,
        false,
        report,
    )?)?;
    let bytes = download(
        format!("{}{}", base, archive(v)),
        128 * 1024 * 1024,
        false,
        report,
    )?;
    let dir = root().join("updates");
    fs::create_dir_all(&dir)?;
    let stage = dir.join(format!("stage-{}", stamp()));
    fs::create_dir(&stage)?;
    let result =
        extract(&bytes, &sums, &stage, v).and_then(|_| apply(root(), &stage, &current, v, report));
    for name in FILES {
        let _ = fs::remove_file(stage.join(name));
    }
    let _ = fs::remove_dir(stage);
    result
}
pub fn launch(recovery: bool, dark: bool) -> Result<()> {
    let dir = root().join(format!("updates/helper-{VERSION}"));
    fs::create_dir_all(&dir)?;
    let helper = dir.join("MihomoUpdate.exe");
    let src = env::current_exe()?;
    if digest(&helper)? != digest(&src)? {
        let tmp = dir.join(format!("{}.tmp", std::process::id()));
        fs::copy(&src, &tmp)?;
        replace(&tmp, &helper, None)?;
    }
    let mut c = hidden(&helper);
    c.current_dir(dir)
        .arg("--embedded")
        .stdout(Stdio::null())
        .stderr(Stdio::null());
    if recovery {
        c.arg("--recover");
    }
    if dark {
        c.arg("--dark");
    }
    c.spawn()?;
    Ok(())
}
pub fn entry(args: &[String], embedded: bool) -> Result<i32> {
    let has = |s: &str| args.iter().any(|a| a == s);
    if has("--license") {
        licenses();
        return Ok(0);
    }
    let _lock = system::gate("Updater", 0)?;
    let recovery = has("--recover");
    if recovery || marker(root()).exists() {
        let mutex = if cfg!(feature = "sandbox") {
            r"Local\MihomoAIRoute.Test"
        } else {
            r"Local\MihomoAIRoute"
        };
        let h = system::Handle(unsafe {
            windows_sys::Win32::System::Threading::CreateMutexW(null(), 0, wide(mutex).as_ptr())
        });
        unsafe {
            use windows_sys::Win32::System::Threading::*;
            ensure!(
                matches!(
                    WaitForSingleObject(h.0, 10000),
                    WAIT_OBJECT_0 | WAIT_ABANDONED
                ),
                "请先退出托盘程序"
            );
            let r = recover(root());
            ReleaseMutex(h.0);
            r?;
        }
        if recovery {
            if embedded {
                hidden(root().join(FILES[0])).arg("--tray").spawn()?;
            }
            return Ok(0);
        }
    }
    if has("--check") || has("--install") {
        let cur = installed(root())?;
        let next = latest()?;
        let do_it = has("--install") && version(&next)? > version(&cur)?;
        if do_it {
            install(&next, &|s| eprintln!("{s}"))?
        }
        emit(
            &json!({"current":if do_it{&next}else{&cur},"latest":next,"updated":do_it}).to_string(),
        );
    } else {
        window::run(true, has("--dark"))?
    }
    Ok(0)
}

#[cfg(test)]
mod tests {
    use super::*;
    fn folder(id: &str) -> PathBuf {
        let path = env::temp_dir().join(format!("airoute-{id}-{}-{}", std::process::id(), stamp()));
        fs::create_dir(&path).unwrap();
        path
    }
    #[test]
    fn version_and_origins() {
        assert!(newer("0.10.0", "0.9.9").unwrap());
        for s in ["0.10.0-beta", "0.1", "0.02.1", "../1.2.3", "1.2.3.0"] {
            assert!(version(s).is_err())
        }
        assert!(allowed(RELEASES));
        for url in [
            "https://github.com.evil.invalid/",
            "https://github.com@evil.invalid/",
            "https://github.com\\@evil.invalid/",
            "http://github.com/",
        ] {
            assert!(!allowed(url))
        }
    }
    #[test]
    fn recovery_checks_all_files_before_replacing_anything() -> Result<()> {
        let root = folder("recover");
        let sub = "backup-0.9.0-20260101-010101-001";
        let backup = root.join("updates").join(sub);
        fs::create_dir_all(&backup)?;
        for name in FILES {
            fs::write(root.join(name), "old")?
        }
        let before = snapshot(&root)?;
        assert_eq!(
            txt(&before[0]),
            hash(b"old")
                .to_ascii_uppercase()
                .as_bytes()
                .chunks(2)
                .map(|b| std::str::from_utf8(b).unwrap())
                .collect::<Vec<_>>()
                .join("-")
        );
        for name in &FILES[..3] {
            fs::rename(root.join(name), backup.join(name))?;
            fs::write(root.join(name), "new")?
        }
        let after = snapshot(&root)?;
        fs::write(
            marker(&root),
            json!({"folder":sub,"before":before,"after":after}).to_string(),
        )?;
        fs::write(root.join(FILES[1]), "local change")?;
        assert!(recover(&root).is_err());
        assert_eq!(fs::read(root.join(FILES[2]))?, b"new");
        fs::write(root.join(FILES[1]), "new")?;
        recover(&root)?;
        assert_eq!(snapshot(&root)?, before);
        assert!(!marker(&root).exists());
        fs::remove_dir_all(root)?;
        Ok(())
    }
    #[test]
    fn verify_package() -> Result<()> {
        let dist = Path::new(env!("CARGO_MANIFEST_DIR")).join("../dist");
        let mut zip = zip::ZipWriter::new(Cursor::new(vec![]));
        for name in FILES {
            zip.start_file(
                name,
                zip::write::FileOptions::default()
                    .compression_method(zip::CompressionMethod::Stored),
            )?;
            zip.write_all(&fs::read(dist.join(name))?)?;
        }
        let bytes = zip.finish()?.into_inner();
        let sums = format!("{}  {}", hash(&bytes), archive(VERSION));
        let stage = folder("zip");
        assert!(extract(&bytes, "BAD", &stage, VERSION).is_err());
        assert_eq!(fs::read_dir(&stage)?.count(), 0);
        extract(&bytes, &sums, &stage, VERSION)?;
        assert_eq!(snapshot(&stage)?, snapshot(&dist)?);
        fs::remove_dir_all(stage)?;
        Ok(())
    }
    // 只在隔离构建中使用本机保存的旧版测试副本，禁止读取用户安装目录。
    #[cfg(feature = "sandbox")]
    #[test]
    #[ignore]
    fn upgrade_from_sandbox() -> Result<()> {
        let root = folder("fixture");
        ROOT.get_or_init(|| root.clone());
        let base = Path::new(env!("CARGO_MANIFEST_DIR")).join("../build/ui/rust-work");
        let stage = root.join("stage");
        fs::create_dir(&stage)?;
        fs::create_dir(root.join("data"))?;
        fs::create_dir(root.join("updates"))?;
        fs::write(root.join("data/state.json"), "{}")?;
        fs::write(root.join("data/icon-color.txt"), "lilac")?;
        for name in FILES {
            let path = base.join("bench-rust").join(name);
            if path.exists() {
                fs::copy(path, root.join(name))?;
            }
            fs::copy(base.join("candidate").join(name), stage.join(name))?;
        }
        let v = installed(&root)?;
        ensure!(v == "0.9.0");
        let gate = system::gate("Updater", 0)?;
        let result = (|| -> Result<()> {
            let old = ctl(&root, "start")?;
            ensure!(old["version"] == v);
            let original = snapshot(&root)?;
            CANCEL.store(true, Ordering::Relaxed);
            ensure!(apply(&root, &stage, &v, VERSION, &|_| {}).is_err());
            CANCEL.store(false, Ordering::Relaxed);
            ensure!(ctl(&root, "status")?["pid"] == old["pid"] && snapshot(&root)? == original);
            use std::os::windows::fs::OpenOptionsExt;
            let locked = fs::OpenOptions::new()
                .read(true)
                .share_mode(1)
                .open(root.join("engine.cjs"))?;
            let err = apply(&root, &stage, &v, VERSION, &|_| {}).unwrap_err();
            drop(locked);
            ensure!(err.to_string().contains("已恢复旧版"), "{err:?}");
            ensure!(
                snapshot(&root)? == original
                    && !marker(&root).exists()
                    && !stage.join(FILES[0]).exists()
            );
            for name in FILES {
                fs::copy(base.join("candidate").join(name), stage.join(name))?;
            }
            apply(&root, &stage, &v, VERSION, &|_| {
                CANCEL.store(true, Ordering::Relaxed)
            })?;
            let new = ctl(&root, "status")?;
            ensure!(new["version"] == VERSION && num(&new["workerPid"]) > 0);
            ensure!(
                fs::read_to_string(root.join("data/icon-color.txt"))? == "lilac"
                    && fs::read_to_string(root.join("data/state.json"))? == "{}"
            );
            Ok(())
        })();
        drop(gate);
        let stopped = ctl(&root, "stop");
        result?;
        stopped?;
        fs::remove_dir_all(root)?;
        Ok(())
    }
}
