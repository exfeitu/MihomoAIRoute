//! 所有尺寸都用 96 DPI 下的逻辑像素。文字、图标和鼠标命中用同一个缩放比例。
use super::*;
use std::{collections::HashMap, ptr::null_mut};
use windows::{
    core::w,
    Win32::{
        Foundation::RECT as Bounds,
        Graphics::{
            Direct2D::{Common::*, *},
            DirectWrite::*,
            Dxgi::Common::DXGI_FORMAT_B8G8R8A8_UNORM,
            Gdi::HDC,
        },
    },
};
pub const COLORS: [&str; 8] = [
    "gold", "cream", "clay", "mint", "rose", "sky", "lilac", "night",
];
pub const LABELS: [&str; 8] = [
    "虎斑金",
    "奶油白",
    "陶土橙",
    "薄荷绿",
    "玫瑰粉",
    "晴空蓝",
    "丁香紫",
    "夜幕黑",
];
pub fn palette() -> &'static str {
    let saved = fs::read_to_string(home().join("icon-color.txt")).unwrap_or_default();
    COLORS
        .into_iter()
        .find(|s| *s == saved.trim())
        .unwrap_or("gold")
}
pub fn frame(name: &str, px: i32) -> &'static [u8] {
    macro_rules! ico {
        ($id:literal) => {
            include_bytes!(concat!("../../../../build/icons/", $id, ".ico"))
        };
    }
    let b: &[u8] = match name {
        "cream" => ico!("cream"),
        "clay" => ico!("clay"),
        "rose" => ico!("rose"),
        "mint" => ico!("mint"),
        "sky" => ico!("sky"),
        "lilac" => ico!("lilac"),
        "night" => ico!("night"),
        _ => include_bytes!("../../../../build/tray.ico"),
    };
    let e = b[6..]
        .chunks_exact(16)
        .take(b[4] as usize)
        .min_by_key(|e| ((if e[0] == 0 { 256 } else { e[0] as i32 }) - px).abs())
        .unwrap();
    let size = u32::from_le_bytes(e[8..12].try_into().unwrap()) as usize;
    let start = u32::from_le_bytes(e[12..].try_into().unwrap()) as usize;
    &b[start..start + size]
}
pub fn flag(code: &str) -> Option<&'static [u8]> {
    include!("../../../../build/flags.rs")
}
pub fn icon(name: &str, size: i32) -> HICON {
    let bytes = flag(name).unwrap_or_else(|| frame(name, size));
    unsafe {
        CreateIconFromResourceEx(
            bytes.as_ptr(),
            bytes.len() as u32,
            1,
            0x30000,
            size,
            size,
            0,
        )
    }
}
#[derive(Clone, Copy, Default, Debug)]
pub struct R(pub i32, pub i32, pub i32, pub i32);
impl R {
    pub fn has(self, x: i32, y: i32) -> bool {
        x >= self.0 && y >= self.1 && x < self.0 + self.2 && y < self.1 + self.3
    }
    pub fn pad(self, d: i32) -> Self {
        Self(self.0 + d, self.1, self.2 - 2 * d, self.3)
    }
    fn bounds(self) -> D2D_RECT_F {
        D2D_RECT_F {
            left: self.0 as _,
            top: self.1 as _,
            right: (self.0 + self.2) as _,
            bottom: (self.1 + self.3) as _,
        }
    }
}
#[derive(Clone, Copy)]
pub struct Theme {
    pub bg: u32,
    pub side: u32,
    pub surface: u32,
    pub ink: u32,
    pub dim: u32,
    pub line: u32,
    pub hover: u32,
    pub soft: u32,
    pub accent: u32,
    pub green: u32,
    pub blue: u32,
    pub red: u32,
    pub down: u32,
    pub up: u32,
}
pub fn theme(dark: bool) -> Theme {
    if dark {
        Theme {
            bg: 0x242421,
            side: 0x1e1e1b,
            surface: 0x31312e,
            ink: 0xf4f1ea,
            dim: 0xc1bdb4,
            line: 0x4c4b45,
            hover: 0x3b3a35,
            soft: 0x51352a,
            accent: 0xff9974,
            green: 0x69d5ae,
            blue: 0x9eafff,
            red: 0xff998a,
            down: 0x47d7b7,
            up: 0xa4adff,
        }
    } else {
        Theme {
            bg: 0xfaf9f5,
            side: 0xf1efe8,
            surface: 0xffffff,
            ink: 0x191918,
            dim: 0x59574f,
            line: 0xddd9ce,
            hover: 0xeeeae1,
            soft: 0xf1dfd2,
            accent: 0xb84825,
            green: 0x176943,
            blue: 0x243f98,
            red: 0xb72b1e,
            down: 0x009b77,
            up: 0x233881,
        }
    }
}
fn rgb(c: u32) -> D2D1_COLOR_F {
    D2D1_COLOR_F {
        r: (c >> 16 & 255) as f32 / 255.,
        g: (c >> 8 & 255) as f32 / 255.,
        b: (c & 255) as f32 / 255.,
        a: 1.,
    }
}
pub struct Painter {
    rt: ID2D1DCRenderTarget,
    write: IDWriteFactory,
    brush: ID2D1SolidColorBrush,
    fonts: HashMap<(i32, bool, bool), IDWriteTextFormat>,
    icons: HashMap<(String, i32), HICON>,
    images: Vec<(R, HICON)>,
    pub t: Theme,
    pub mouse: (i32, i32),
    pub hits: Vec<(R, String)>,
    pub focus: String,
    pub hint: String,
    pub scale: f32,
}
impl Drop for Painter {
    fn drop(&mut self) {
        for i in self.icons.values() {
            unsafe {
                DestroyIcon(*i);
            }
        }
    }
}
impl Painter {
    pub fn new() -> Result<Self> {
        unsafe {
            let f: ID2D1Factory = D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, None)?;
            let write = DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED)?;
            let rt = f.CreateDCRenderTarget(&D2D1_RENDER_TARGET_PROPERTIES {
                r#type: D2D1_RENDER_TARGET_TYPE_SOFTWARE,
                pixelFormat: D2D1_PIXEL_FORMAT {
                    format: DXGI_FORMAT_B8G8R8A8_UNORM,
                    alphaMode: D2D1_ALPHA_MODE_IGNORE,
                },
                dpiX: 96.,
                dpiY: 96.,
                ..Default::default()
            })?;
            let brush = rt.CreateSolidColorBrush(&rgb(0), None)?;
            Ok(Self {
                rt,
                write,
                brush,
                fonts: HashMap::new(),
                icons: HashMap::new(),
                images: vec![],
                t: theme(false),
                mouse: (-1, -1),
                hits: vec![],
                focus: String::new(),
                hint: String::new(),
                scale: 1.,
            })
        }
    }
    pub unsafe fn begin(
        &mut self,
        hdc: *mut std::ffi::c_void,
        w: i32,
        h: i32,
        dpi: u32,
        dark: bool,
    ) -> Result<()> {
        self.t = theme(dark);
        self.hits.clear();
        self.images.clear();
        self.hint.clear();
        self.scale = dpi as f32 / 96.;
        self.rt.BindDC(
            HDC(hdc),
            &Bounds {
                left: 0,
                top: 0,
                right: w,
                bottom: h,
            },
        )?;
        self.rt.SetDpi(dpi as f32, dpi as f32);
        self.rt.BeginDraw();
        self.rt.Clear(Some(&rgb(self.t.bg)));
        Ok(())
    }
    pub unsafe fn end(&mut self, dc: *mut std::ffi::c_void) -> Result<()> {
        self.rt.EndDraw(None, None)?;
        let px = |v: i32| (v as f32 * self.scale).round() as i32;
        for &(R(x, y, w, h), icon) in &self.images {
            DrawIconEx(
                dc,
                px(x),
                px(y),
                icon,
                px(w),
                px(h),
                0,
                null_mut(),
                DI_NORMAL,
            );
        }
        Ok(())
    }
    pub fn image(&mut self, r: R, key: &str) {
        let n = (r.2 as f32 * self.scale).round() as i32;
        let h = *self
            .icons
            .entry((key.into(), n))
            .or_insert_with(|| icon(key, n));
        if !h.is_null() {
            self.images.push((r, h))
        }
    }
    pub fn cover(&mut self, r: R) {
        self.images.retain(|(i, _)| {
            i.0 + i.2 <= r.0 || i.1 + i.3 <= r.1 || i.0 >= r.0 + r.2 || i.1 >= r.1 + r.3
        });
    }
    pub fn rect(&self, r: R, c: u32, rad: i32) {
        if r.2 <= 0 || r.3 <= 0 {
            return;
        }
        unsafe {
            self.brush.SetColor(&rgb(c));
            if rad == 0 {
                self.rt.FillRectangle(&r.bounds(), &self.brush)
            } else {
                self.rt.FillRoundedRectangle(
                    &D2D1_ROUNDED_RECT {
                        rect: r.bounds(),
                        radiusX: rad as _,
                        radiusY: rad as _,
                    },
                    &self.brush,
                )
            }
        }
    }
    pub fn frame(&self, r: R, bg: u32, border: u32, rad: i32) {
        self.rect(r, border, rad);
        self.rect(R(r.0 + 1, r.1 + 1, r.2 - 2, r.3 - 2), bg, (rad - 1).max(0))
    }
    pub fn text(
        &mut self,
        r: R,
        label: impl AsRef<str>,
        size: i32,
        c: u32,
        bold: bool,
        align: i32,
    ) {
        let s = label.as_ref();
        if r.2 < 2 || s.is_empty() {
            return;
        }
        let symbol = s
            .chars()
            .next()
            .is_some_and(|ch| ('\u{E000}'..='\u{F8FF}').contains(&ch));
        unsafe {
            let k = (size, bold, symbol);
            if !self.fonts.contains_key(&k) {
                let family = if symbol {
                    w!("Segoe MDL2 Assets")
                } else {
                    w!("Microsoft YaHei UI")
                };
                let Ok(font) = self.write.CreateTextFormat(
                    family,
                    None,
                    if bold {
                        DWRITE_FONT_WEIGHT_BOLD
                    } else {
                        DWRITE_FONT_WEIGHT_NORMAL
                    },
                    DWRITE_FONT_STYLE_NORMAL,
                    DWRITE_FONT_STRETCH_NORMAL,
                    size as f32,
                    w!("zh-CN"),
                ) else {
                    return;
                };
                let _ = font.SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
                let _ = font.SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
                if let Ok(sign) = self.write.CreateEllipsisTrimmingSign(&font) {
                    let _ = font.SetTrimming(
                        &DWRITE_TRIMMING {
                            granularity: DWRITE_TRIMMING_GRANULARITY_CHARACTER,
                            ..Default::default()
                        },
                        &sign,
                    );
                }
                self.fonts.insert(k, font);
            }
            let f = &self.fonts[&k];
            let _ = f.SetTextAlignment(match align {
                1 => DWRITE_TEXT_ALIGNMENT_CENTER,
                2 => DWRITE_TEXT_ALIGNMENT_TRAILING,
                _ => DWRITE_TEXT_ALIGNMENT_LEADING,
            });
            self.brush.SetColor(&rgb(c));
            let chars: Vec<u16> = s.encode_utf16().collect();
            self.rt.DrawText(
                &chars,
                f,
                &r.bounds(),
                &self.brush,
                D2D1_DRAW_TEXT_OPTIONS_CLIP,
                DWRITE_MEASURING_MODE_NATURAL,
            );
        }
    }
    pub fn label(&mut self, r: R, v: impl AsRef<str>) {
        self.text(r, v, 14, self.t.ink, false, 0)
    }
    pub fn small(&mut self, r: R, v: impl AsRef<str>) {
        self.text(r, v, 12, self.t.dim, false, 0)
    }
    pub fn hit(&mut self, r: R, id: impl Into<String>) -> bool {
        let id = id.into();
        let hot = r.has(self.mouse.0, self.mouse.1) || (!self.focus.is_empty() && self.focus == id);
        if !id.is_empty() {
            self.hits.push((r, id))
        }
        hot
    }
    pub fn target(&self, x: i32, y: i32) -> String {
        self.hits
            .iter()
            .rev()
            .find(|(r, _)| r.has(x, y))
            .map(|v| v.1.clone())
            .unwrap_or_default()
    }
    // 0 纯文字，1 描边，2 主操作，3 已选，4 下拉，5 不可用。
    pub fn btn(&mut self, r: R, label: impl AsRef<str>, id: impl Into<String>, style: i32) {
        let hot = style != 5 && self.hit(r, id);
        let t = self.t;
        match style {
            1 | 4 => self.frame(r, t.surface, if hot { t.accent } else { t.line }, 9),
            2 => self.rect(r, if hot { 0xab411f } else { 0xc4502c }, r.3 / 2),
            3 => self.rect(r, t.soft, 8),
            _ if hot => self.rect(r, t.hover, 8),
            _ => {}
        }
        let c = match style {
            2 => 0xffffff,
            3 => t.accent,
            5 => t.dim,
            _ => t.ink,
        };
        if style == 4 {
            self.text(R(r.0 + 10, r.1, r.2 - 34, r.3), label, 13, c, false, 0);
            self.text(
                R(r.0 + r.2 - 27, r.1, 21, r.3),
                "\u{e70d}",
                12,
                t.dim,
                false,
                1,
            )
        } else {
            self.text(
                r.pad(3),
                label,
                if r.3 < 30 { 12 } else { 14 },
                c,
                style == 3,
                1,
            )
        }
    }
    pub fn scroll(&mut self, r: R, pos: usize, total: usize, shown: usize, key: &str) {
        if total <= shown || r.3 < 20 {
            return;
        }
        let hot = self.hit(r, format!("scroll:{key}"));
        let h = (r.3 * shown as i32 / total as i32).max(18);
        let y = r.1 + (r.3 - h) * pos.min(total - shown) as i32 / (total - shown) as i32;
        self.rect(
            R(r.0 + 2, y, if hot { 7 } else { 4 }, h),
            if hot {
                self.t.dim
            } else if self.t.bg < 0x888888 {
                0x77756d
            } else {
                0xbcb7ac
            },
            3,
        )
    }
}
