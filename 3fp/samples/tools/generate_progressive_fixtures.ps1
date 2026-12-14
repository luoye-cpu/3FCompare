# ══════════════════════════════════════════════════════════════════════════════
# generate_progressive_fixtures.ps1 —— 渐进式解码 e2e 的三类测试夹具
#
# 生成（并自证）docs/100（AVIF 渐进式与 grid 修复，2026-10-20）e2e 需要的三类夹具：
#
#   1. media/avif-progressive/layered.avif —— 分层（渐进式）AVIF，800x600。
#      结构 = iloc 最后一个（唯一一个）item 有 2 个**首尾相接**的 extent
#      （基层 + 增强层 OBU 段），正是 3FP/Core/AvifIlocShim.cpp RepairInPlace
#      判定链要修的结构：FFmpeg 对它直接报
#      "iloc: extent_count > 1 is not implemented"（打开阶段即失败）。
#      本脚本自证三步：(a) 修复前 ffmpeg 必须报该错误（证明夹具踩中触发条件）；
#      (b) 用与 shim 相同的三字段写入做 extent 合并（临时目录，不动原件）；
#      (c) 合并后的字节 ffmpeg 必须解出 800x600（libdav1d 只出顶层图）。
#
#   2. media/avif-progressive/grid.avif —— grid AVIF，canvas 1024x770，
#      5 条 1024x154 tile 流垂直拼接（对齐 docs/100 §5 的 sofa_grid 真值：
#      yuv420p、Tile Grid stream group、disposition default）。
#      注意 tile 尺寸必须偶数（1024/154 均偶）才能 4:2:0。
#      自证：ffprobe -show_stream_groups 报 "Tile Grid" 组（5 流、coded 1024x770），
#      ffmpeg 直接解出 1024x770（FFmpeg 原生支持 grid）。
#
#   3. media/edge/10{a,b,c}_progressive_*.jpg —— SOF2（0xFFC2）渐进 JPEG x3：
#      a=4:2:0 彩色 1920x1080、b=灰度 1920x1080、c=大尺寸 4400x3200（≥4000 宽）。
#      编码用 PIL progressive=True（FFmpeg 的 mjpeg 编码器只出 baseline）。
#
# 工具来源：avifenc 取自 C:\PLAN\ffmpegPictureUI（libavif 1.4.2，含 --progressive /
# --grid）；若手头没有，可在独立目录 vcpkg 安装 libavif[core,tools] 自取
# avifenc.exe，不要动 3fp/kernel 的 vcpkg 配置。
#
# 用法（PowerShell）：
#   powershell -ExecutionPolicy Bypass -File 3fp\samples\tools\generate_progressive_fixtures.ps1
#   ... -VerifyOnly                                  # 只核验已有夹具
#   ... -Avifenc <路径> -Ffmpeg <路径> -Python <路径>  # 工具路径全部参数化
#
# 铁律 3：样张本体（3fp/samples/media/）不入库，生成脚本入库。
# 脚本幂等：重复运行覆盖产物；临时文件全部落在 3fp/build/sampletmp。
# ══════════════════════════════════════════════════════════════════════════════
param(
    [string]$Avifenc = 'C:\PLAN\ffmpegPictureUI\publish\PLAN\artifacts\avifenc.exe',
    [string]$Ffmpeg  = 'C:\PLAN\FFmpeg\ffmpeg.exe',
    [string]$Ffprobe = 'C:\PLAN\FFmpeg\ffprobe.exe',
    [string]$Python  = 'C:\Users\20210\AppData\Local\Programs\Python\Python312\python.exe',
    [switch]$VerifyOnly
)

$ToolsDir = $PSScriptRoot
$MediaDir = (Resolve-Path (Join-Path $ToolsDir '..\media')).Path
$OutAVIF  = Join-Path $MediaDir 'avif-progressive'
$EdgeDir  = Join-Path $MediaDir 'edge'
$TmpDir   = Join-Path $ToolsDir '..\..\..\3fp\build\sampletmp'

foreach ($tool in @($Avifenc, $Ffmpeg, $Ffprobe, $Python)) {
    if (-not (Test-Path $tool)) {
        throw "缺工具：$tool（-Avifenc/-Ffmpeg/-Ffprobe/-Python 可指定路径）"
    }
}
New-Item -ItemType Directory -Force -Path $TmpDir | Out-Null
if ($VerifyOnly) {
    foreach ($d in @($OutAVIF, $EdgeDir)) {
        if (-not (Test-Path $d)) { throw "核验模式但缺目录：$d" }
    }
} else {
    New-Item -ItemType Directory -Force -Path $OutAVIF, $EdgeDir | Out-Null
}

# 原生命令大量使用 2>&1 / 2>$null：不能用 ErrorActionPreference=Stop（PS 5.1 会把
# stderr 记录升格为终止错误），一切失败都以 $LASTEXITCODE + 显式判定为准。
$ErrorActionPreference = 'Continue'

$OK = 0; $FAIL = 0; $SKIP = 0
$FailedNames = New-Object System.Collections.Generic.List[string]

function Pass([string]$desc) { Write-Host "  OK  $desc";        $script:OK++;   return $true }
function Fail([string]$desc) { Write-Host "  XX  $desc";        $script:FAIL++; $script:FailedNames.Add($desc); return $false }
function Skip([string]$desc) { Write-Host "  --  $desc（跳过）"; $script:SKIP++; return $false }

# 结构解析：iloc 逐字段（与 shim 的 ParseIloc 同链路）/ JPEG 标记流（找 SOF2）。
# 以 JSON 汇总输出，PS 侧据此断言。纯 ASCII：PS 5.1 管道给原生命令的编码不可控。
$STRUCT_CODE = @'
import json, sys
KNOWN_BRANDS = {b"avif", b"avis", b"heic", b"heix", b"heim", b"heis",
                b"hevc", b"hevx", b"hevm", b"hevs", b"mif1", b"msf1", b"miaf"}

def read_u(d, p, w):
    v = 0
    for i in range(w):
        v = (v << 8) | d[p + i]
    return v

def find_box(d, start, end, btype):
    pos = start
    while pos + 8 <= end:
        size = read_u(d, pos, 4); header = 8
        if size == 1:
            header = 16; size = read_u(d, pos + 8, 8)
        if size == 0:
            size = end - pos
        if size < header or pos + size > end:
            return None
        if d[pos + 4:pos + 8] == btype:
            return (pos, pos + size, pos + header)
        pos += size
    return None

def parse_iloc(path):
    d = open(path, "rb").read()
    out = {"bytes": len(d)}
    ftyp = find_box(d, 0, len(d), b"ftyp")
    meta = find_box(d, 0, len(d), b"meta") if ftyp else None
    iloc = find_box(d, meta[2] + 4, meta[1], b"iloc") if meta else None
    if not iloc:
        out["error"] = "ftyp/meta/iloc not found"
        return out
    out["major_brand"] = d[ftyp[2]:ftyp[2] + 4].decode("latin1")
    pos = iloc[2]
    version = d[pos]
    pos += 4                        # version(1) + flags(3), now at packed byte
    offset_size = d[pos] >> 4; length_size = d[pos] & 0xF; pos += 1
    base_offset_size = d[pos] >> 4
    index_size = (d[pos] & 0xF) if version else 0
    pos += 1
    n_id = 2 if version < 2 else 4
    item_count = read_u(d, pos, n_id); pos += n_id
    items = []
    for _ in range(item_count):
        item_id = read_u(d, pos, n_id); pos += n_id
        cmethod = None
        if version > 0:
            cmethod = read_u(d, pos, 2) & 0xF; pos += 2
        pos += 2                     # data_reference_index (present in HEIF v0 too)
        pos += base_offset_size
        extent_count = read_u(d, pos, 2); pos += 2
        offset_field = pos
        extents = []
        for i in range(extent_count):
            off = read_u(d, pos, offset_size) if offset_size else 0; pos += offset_size
            ln = read_u(d, pos, length_size) if length_size else 0; pos += length_size
            extents.append([off, ln])
        items.append({"id": item_id, "construction_method": cmethod,
                      "extent_count": extent_count, "extents": extents})
    out["iloc_version"] = version; out["offset_size"] = offset_size
    out["length_size"] = length_size; out["index_size"] = index_size
    out["item_count"] = item_count; out["items"] = items
    return out

def parse_jpeg(path):
    d = open(path, "rb").read()
    out = {"bytes": len(d)}
    pos, sof = 2, None
    while pos + 4 <= len(d):
        if d[pos] != 0xFF:
            out["error"] = "marker desync at %d" % pos; break
        m = d[pos + 1]
        while m == 0xFF and pos + 2 < len(d):
            pos += 1; m = d[pos + 1]
        if m in (0xD8, 0x01) or 0xD0 <= m <= 0xD7:
            pos += 2; continue
        seg_len = read_u(d, pos + 2, 2)
        if 0xC0 <= m <= 0xCF and m not in (0xC4, 0xC8, 0xCC):
            n = d[pos + 9]
            comps = []
            for c in range(n):
                b = pos + 10 + c * 3
                comps.append({"id": d[b], "h": d[b + 1] >> 4, "v": d[b + 1] & 0xF})
            sof = {"marker": "FF%02X" % m, "offset": pos,
                   "width": read_u(d, pos + 7, 2), "height": read_u(d, pos + 5, 2),
                   "components": comps}
            break
        if m == 0xDA:
            break
        pos += 2 + seg_len
    out["sof"] = sof
    out["is_progressive"] = bool(sof and sof["marker"] == "FFC2")
    return out

res = {}
for path in sys.argv[1:]:
    with open(path, "rb") as fh:
        head = fh.read(2)
    res[path] = parse_jpeg(path) if head == b"\xff\xd8" else parse_iloc(path)
print(json.dumps(res))
'@

# AvifIlocShim::RepairInPlace 的逐字节复刻（同样三条写入），只落在临时副本上。
$REPAIR_CODE = @'
import json, sys

def read_u(d, p, w):
    v = 0
    for i in range(w):
        v = (v << 8) | d[p + i]
    return v

def write_u(d, p, w, v):
    for i in range(w):
        d[p + i] = (v >> (8 * (w - 1 - i))) & 0xFF

def find_box(d, start, end, btype):
    pos = start
    while pos + 8 <= end:
        size = read_u(d, pos, 4); header = 8
        if size == 1:
            header = 16; size = read_u(d, pos + 8, 8)
        if size == 0:
            size = end - pos
        if d[pos + 4:pos + 8] == btype:
            return (pos, pos + size, pos + header)
        pos += size
    return None

src, dst = sys.argv[1], sys.argv[2]
d = bytearray(open(src, "rb").read())
meta = find_box(d, 0, len(d), b"meta")
iloc = find_box(d, meta[2] + 4, meta[1], b"iloc")
pos = iloc[2] + 4
offset_size = d[pos] >> 4; length_size = d[pos] & 0xF; pos += 1
base_offset_size = d[pos] >> 4; pos += 1
item_count = read_u(d, pos, 2); pos += 2
info = None
for _ in range(item_count):
    pos += 2 + 2 + base_offset_size      # item_ID + data_reference_index + base_offset
    extent_count_field = pos
    extent_count = read_u(d, pos, 2); pos += 2
    offset_field = pos
    extents = []
    for i in range(extent_count):
        off = read_u(d, pos, offset_size); pos += offset_size
        ln = read_u(d, pos, length_size); pos += length_size
        extents.append((off, ln))
    if _ == item_count - 1 and extent_count >= 2:
        ordered = sorted(extents)
        contiguous = all(ordered[i - 1][0] + ordered[i - 1][1] == ordered[i][0]
                         for i in range(1, len(ordered)))
        total = sum(ln for _, ln in ordered)
        write_u(d, extent_count_field, 2, 1)                        # extent_count -> 1
        write_u(d, offset_field, offset_size, ordered[0][0])        # extent0.offset
        write_u(d, offset_field + offset_size, length_size, total)  # extent0.length
        info = {"extent_count": extent_count, "contiguous": contiguous,
                "merged_offset": ordered[0][0], "merged_length": total,
                "first_length_was": ordered[0][1], "file_bytes": len(d)}
        break
open(dst, "wb").write(d)
print(json.dumps(info))
'@

# 渐进 JPEG：PIL progressive=True。subsampling=2 即 4:2:0；灰度单分量无子采样。
$JPEG_CODE = @'
import os, sys
from PIL import Image
tmp, out = sys.argv[1], sys.argv[2]
jobs = [
    ("color_src.png",  "10a_progressive_color.jpg", dict(quality=88, subsampling=2)),
    ("color_src.png",  "10b_progressive_gray.jpg",  dict(quality=88)),
    ("large_src.png",  "10c_progressive_large.jpg", dict(quality=82, subsampling=2)),
]
for src, dst, kw in jobs:
    im = Image.open(os.path.join(tmp, src))
    if dst.endswith("gray.jpg"):
        im = im.convert("L")
    im.save(os.path.join(out, dst), "JPEG", progressive=True, **kw)
    print(dst, os.path.getsize(os.path.join(out, dst)), im.size)
'@

function Invoke-Python([string]$code) {
    # 调用方可能传数组（如三个 JPEG 路径）：数组绑进 $Args 会成嵌套元素，
    # 原生命令只会把它字符串化成一个参数 —— 先拍平。
    $flat = @($code)
    foreach ($a in @($Args)) {
        if ($null -eq $a) { continue }
        if ($a -is [System.Array]) { $flat += @($a) } else { $flat += $a }
    }
    $out = $flat[0] | & $Python -I - @($flat | Select-Object -Skip 1)
    if ($LASTEXITCODE -ne 0) {
        throw "python 结构解析失败（退出码 $LASTEXITCODE）"
    }
    return ($out -join "`n")
}

# ══════════════════════════════════════════════════════════════════════════════
if (-not $VerifyOnly) {
    Write-Host "══ 生成夹具（avifenc: $((& $Avifenc --version 2>&1) | Select-Object -First 1)）══"

    # ── 源图：ffmpeg lavfi testsrc2（与 generate_samples.sh 同一来源）─────────────
    Write-Host "[0] build/sampletmp/ 源图"
    $sources = @(
        @{ name = 'prog_src.png';  args = 'testsrc2=s=800x600:r=1' },
        @{ name = 'grid_src.png';  args = 'testsrc2=s=1024x770:r=1' },
        @{ name = 'color_src.png'; args = 'testsrc2=s=1920x1080:r=1' },
        @{ name = 'large_src.png'; args = 'testsrc2=s=4400x3200:r=1' }
    )
    foreach ($s in $sources) {
        & $Ffmpeg -hide_banner -loglevel error -f lavfi -i $s.args -frames:v 1 `
            -y (Join-Path $TmpDir $s.name) 2>$null
        if ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $TmpDir $s.name))) {
            Pass "源图 $($s.name)" | Out-Null
        } else { Fail "源图 $($s.name)" | Out-Null }
    }

    # ── 1. 分层 AVIF：--progressive（基层 q10 半分辨率 + 增强层全分辨率）───────────
    Write-Host "[1] avif-progressive/layered.avif"
    $layeredPath = Join-Path $OutAVIF 'layered.avif'
    $encHelp = (& $Avifenc --help 2>&1) | Out-String
    if ($encHelp -match '--progressive') {
        & $Avifenc --progressive -q 50 -y 420 (Join-Path $TmpDir 'prog_src.png') -o $layeredPath 2>&1 | Out-Null
    } elseif ($encHelp -match '--layered') {
        # 旧版 libavif 没有 --progressive：同一输入喂两遍，每遍一个 layer（仍是
        # 多 extent 结构，触发条件不变；渐进观感略差，夹具目的不受影响）。
        Write-Host '  （无 --progressive，退回 --layered 双输入）'
        & $Avifenc --layered -q 50 -y 420 (Join-Path $TmpDir 'prog_src.png') `
            (Join-Path $TmpDir 'prog_src.png') -o $layeredPath 2>&1 | Out-Null
    } else {
        Fail "avifenc 既无 --progressive 也无 --layered（版本过旧？）" | Out-Null
    }
    if ($LASTEXITCODE -eq 0 -and (Test-Path $layeredPath)) { Pass "layered.avif 编码" | Out-Null }
    else { Fail "layered.avif 编码" | Out-Null }

    # ── 2. grid AVIF：1024x770 单图 --grid 1x5（770=5x154，均偶 => 4:2:0 合法）────
    Write-Host "[2] avif-progressive/grid.avif"
    & $Avifenc --grid 1x5 -q 50 -y 420 (Join-Path $TmpDir 'grid_src.png') `
        -o (Join-Path $OutAVIF 'grid.avif') 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $OutAVIF 'grid.avif'))) {
        Pass "grid.avif 编码" | Out-Null
    } else { Fail "grid.avif 编码" | Out-Null }

    # ── 3. 渐进 JPEG x3：PIL progressive=True（FFmpeg 的 mjpeg 只出 baseline）─────
    Write-Host "[3] edge/10{a,b,c}_progressive_*.jpg"
    & $Python -I -c "import PIL" 2>$null
    if ($LASTEXITCODE -ne 0) {
        Write-Host '  （PIL 不可用，尝试 pip install --user pillow）'
        & $Python -m pip install --user pillow --quiet 2>$null | Out-Null
        & $Python -I -c "import PIL" 2>$null
    }
    if ($LASTEXITCODE -eq 0) {
        $JPEG_CODE | & $Python -I - $TmpDir $EdgeDir
        if ($LASTEXITCODE -eq 0) { Pass "渐进 JPEG x3（PIL progressive）" | Out-Null }
        else { Fail "渐进 JPEG x3（PIL progressive）" | Out-Null }
    } else { Fail "PIL 不可用且 pillow 安装失败，无法出渐进 JPEG" | Out-Null }

    Write-Host ""
}

# ══════════════════════════════════════════════════════════════════════════════
Write-Host "══ 核验 ══"
$Layered = Join-Path $OutAVIF 'layered.avif'
$Grid    = Join-Path $OutAVIF 'grid.avif'
$Jpegs   = @('10a_progressive_color.jpg', '10b_progressive_gray.jpg', '10c_progressive_large.jpg') |
    ForEach-Object { Join-Path $EdgeDir $_ }

# ── 结构验证：python 解析（iloc 逐字段 / JPEG 标记流）───────────────────────────
$struct = Invoke-Python $STRUCT_CODE $Layered $Grid $Jpegs | ConvertFrom-Json

# 路径带反斜杠/冒号，属性名取值一律走 PSObject.Properties。
$L = $struct.PSObject.Properties[$Layered].Value
Write-Host "  ── 结构（python 解析）──"
if (-not $L.error -and $L.item_count -ge 1) {
    $last = @($L.items)[-1]
    $exts = @($last.extents)
    $contig = $true
    for ($i = 1; $i -lt $exts.Count; $i++) {
        if (($exts[$i - 1][0] + $exts[$i - 1][1]) -ne $exts[$i][0]) { $contig = $false }
    }
    # iloc v0 没有 construction_method 字段；shim 的 Item 结构默认 0，同语义。
    $cm = if ($null -ne $last.construction_method) { $last.construction_method } else { 0 }
    $shim = ($exts.Count -ge 2) -and $contig -and ($cm -eq 0) -and ($L.index_size -eq 0)
    Write-Host ("    layered.avif: {0}B brand={1} iloc v{2} off/len={3}/{4} idx={5} items={6} last_item extent_count={7} extents={8}" -f `
        $L.bytes, $L.major_brand, $L.iloc_version, $L.offset_size, $L.length_size,
        $L.index_size, $L.item_count, $last.extent_count,
        (($exts | Select-Object -First 4 | ForEach-Object { "[off=$($_[0]) len=$($_[1])]" }) -join ''))
    if ($shim) { Pass "layered：最后 item 有 ≥2 个首尾相接 extent、construction_method=0 ⇒ shim 判定链命中" | Out-Null }
    else { Fail "layered：extent 结构不满足 shim 触发条件" | Out-Null }
} else { Fail "layered：结构解析失败（$($L.error)）" | Out-Null }

$G = $struct.PSObject.Properties[$Grid].Value
if (-not $G.error) {
    $multi = @($G.items | Where-Object { $_.extent_count -gt 1 })
    Write-Host ("    grid.avif: {0}B brand={1} iloc v{2} items={3}（全部单 extent：1 个 grid 配置 + 5 个 tile）" -f `
        $G.bytes, $G.major_brand, $G.iloc_version, $G.item_count)
    if ($G.item_count -eq 6 -and $multi.Count -eq 0) {
        Pass "grid：6 个 item 全部单 extent ⇒ shim 对它一字节不动（符合 docs/100 预期）" | Out-Null
    } else { Fail "grid：item 数/extent 数与预期不符" | Out-Null }
} else { Fail "grid：结构解析失败" | Out-Null }

foreach ($j in $Jpegs) {
    $leaf = Split-Path $j -Leaf
    $J = $struct.PSObject.Properties[$j].Value
    if ($J.is_progressive) {
        $sof = $J.sof
        $samp = ($sof.components | ForEach-Object { "$($_.id):$($_.h)x$($_.v)" }) -join ' '
        Write-Host ("    {0}: {1}B SOF2(FFC2)@{2} {3}x{4} comps[{5}]" -f `
            $leaf, $J.bytes, $sof.offset, $sof.width, $sof.height, $samp)
        Pass "$leaf：SOF2 渐进标记在位" | Out-Null
    } else { Fail "$leaf：未找到 SOF2（0xFFC2）" | Out-Null }
}

# 专项断言：4:2:0 采样、灰度单分量、大尺寸 ≥4000 宽。
$ja = $struct.PSObject.Properties[$Jpegs[0]].Value.sof
$jb = $struct.PSObject.Properties[$Jpegs[1]].Value.sof
$jc = $struct.PSObject.Properties[$Jpegs[2]].Value.sof
if ($ja.components.Count -eq 3 -and $ja.components[0].h -eq 2 -and $ja.components[0].v -eq 2 `
      -and $ja.components[1].h -eq 1 -and $ja.components[1].v -eq 1) {
    Pass "10a：3 分量 Y=2x2/C=1x1 ⇒ 4:2:0" | Out-Null
} else { Fail "10a：采样不是 4:2:0" | Out-Null }
if ($jb.components.Count -eq 1) { Pass "10b：单分量（灰度）" | Out-Null }
else { Fail "10b：不是单分量灰度" | Out-Null }
if ($jc.width -ge 4000) { Pass "10c：宽 $($jc.width) ≥ 4000" | Out-Null }
else { Fail "10c：宽 $($jc.width) < 4000" | Out-Null }

# ── grid 的 stream group 验证（FFmpeg ≥7.1 才有 -show_stream_groups）────────────
Write-Host "  ── ffprobe stream group ──"
$hasGroupsOpt = (& $Ffprobe -hide_banner -h 2>&1 | Out-String) -match 'show_stream_groups'
if ($hasGroupsOpt) {
    $probeJson = (& $Ffprobe -hide_banner -v error -show_stream_groups -of json $Grid) | Out-String
    $groups = ($probeJson | ConvertFrom-Json).stream_groups
    $tg = $groups | Where-Object { $_.type -eq 'Tile Grid' } | Select-Object -First 1
    if ($tg) {
        $comp = $tg.components[0]
        Write-Host ("    Tile Grid 组：id={0} nb_streams={1} canvas={2}x{3} tile0_y={4} tile1_y={5}" -f `
            $tg.id, $tg.nb_streams, $comp.coded_width, $comp.coded_height,
            $comp.subcomponents[0].tile_vertical_offset, $comp.subcomponents[1].tile_vertical_offset)
        if ($tg.nb_streams -eq 5 -and $comp.coded_width -eq 1024 -and $comp.coded_height -eq 770 `
              -and $comp.subcomponents.Count -eq 5) {
            Pass "grid：Tile Grid 组 5 条 1024x154 tile 流，canvas 1024x770" | Out-Null
        } else { Fail "grid：stream group 几何与预期不符" | Out-Null }
    } else { Fail "grid：ffprobe 未报 Tile Grid 组" | Out-Null }
} else { Skip "grid：ffprobe 无 -show_stream_groups（需 FFmpeg ≥7.1），stream group 未核" | Out-Null }

# ── 可解性验证：ffmpeg 实解 ────────────────────────────────────────────────────
Write-Host "  ── ffmpeg 可解性 ──"
# (1) 分层件修复前必须失败，且失败原因正是 extent_count > 1（证明夹具踩中触发条件）。
$preLog = (& $Ffmpeg -hide_banner -i $Layered -frames:v 1 `
    -y (Join-Path $TmpDir 'layered_pre.png') 2>&1) | Out-String
if ($LASTEXITCODE -ne 0 -and $preLog -match 'extent_count > 1') {
    Pass "layered 修复前：ffmpeg 拒绝且原因 = 'iloc: extent_count > 1 is not implemented'" | Out-Null
} else {
    Fail "layered 修复前：未复现 extent_count > 1 拒绝（FFmpeg 已原生支持？夹具触发条件失效）" | Out-Null
}

# (2) 用 shim 的三条写入合并 extent（临时副本），修复后必须解出 800x600。
$repaired = Join-Path $TmpDir 'layered_repaired.avif'
$repInfo = Invoke-Python $REPAIR_CODE $Layered $repaired | ConvertFrom-Json
if ($repInfo -and $repInfo.contiguous) {
    Write-Host ("    shim 复刻修复：extent_count {0}->1，extent0.length {1}->{2}（合并总长）" -f `
        $repInfo.extent_count, $repInfo.first_length_was, $repInfo.merged_length)
} else {
    Fail "layered：extent 合并失败（不连续或解析失败）" | Out-Null
}
& $Ffmpeg -hide_banner -loglevel error -i $repaired -frames:v 1 -update 1 `
    -y (Join-Path $TmpDir 'layered_out.png') 2>$null
$dims = ((& $Ffprobe -hide_banner -v error -show_entries stream=width,height,pix_fmt `
    -of csv=p=0 (Join-Path $TmpDir 'layered_out.png')) | Out-String).Trim() -split ','
if ($LASTEXITCODE -eq 0 -and $dims[0] -eq '800' -and $dims[1] -eq '600') {
    Pass "layered 修复后：ffmpeg 解出 $($dims[0])x$($dims[1]) $($dims[2])（libdav1d 顶层图）" | Out-Null
} else { Fail "layered 修复后：ffmpeg 解码失败或尺寸不对" | Out-Null }

# (3) grid 直接可解（FFmpeg 原生支持 grid）=> 1024x770。
& $Ffmpeg -hide_banner -loglevel error -i $Grid -frames:v 1 -update 1 `
    -y (Join-Path $TmpDir 'grid_out.png') 2>$null
$gdims = ((& $Ffprobe -hide_banner -v error -show_entries stream=width,height `
    -of csv=p=0 (Join-Path $TmpDir 'grid_out.png')) | Out-String).Trim() -split ','
if ($LASTEXITCODE -eq 0 -and $gdims[0] -eq '1024' -and $gdims[1] -eq '770') {
    Pass "grid：ffmpeg 直接解出 $($gdims[0])x$($gdims[1])" | Out-Null
} else { Fail "grid：ffmpeg 解码失败或 canvas 尺寸不对（得到 $($gdims -join 'x')）" | Out-Null }

# (4) JPEG 直接可解。
foreach ($j in $Jpegs) {
    $leaf = Split-Path $j -Leaf
    & $Ffmpeg -hide_banner -loglevel error -i $j -frames:v 1 -update 1 `
        -y (Join-Path $TmpDir "$leaf.png") 2>$null
    $jd = ((& $Ffprobe -hide_banner -v error -show_entries stream=width,height,pix_fmt `
        -of csv=p=0 (Join-Path $TmpDir "$leaf.png")) | Out-String).Trim() -split ','
    if ($LASTEXITCODE -eq 0 -and $jd.Count -ge 2 -and $jd[0] -match '^\d+$') {
        Pass "$leaf：ffmpeg 解出 $($jd[0])x$($jd[1]) $($jd[2])" | Out-Null
    } else { Fail "$leaf：ffmpeg 解码失败" | Out-Null }
}

# (5) 汇总尺寸/字节（生成与核验两种模式都打印，人工核对用）。
Write-Host ""
Write-Host "── 产物清单 ──"
foreach ($f in @($Layered, $Grid) + $Jpegs) {
    $item = Get-Item $f -ErrorAction SilentlyContinue
    if ($item) { Write-Host ("    {0}  {1} B" -f $item.FullName, $item.Length) }
}

Write-Host ""
Write-Host "── 汇总：成功 $OK / 失败 $FAIL / 跳过 $SKIP ──"
if ($FAIL -gt 0) {
    Write-Host ("  失败项：" + ($FailedNames -join '；'))
    exit 1
}
exit 0
