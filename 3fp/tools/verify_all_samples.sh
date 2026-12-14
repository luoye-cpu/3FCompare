#!/bin/bash
# ══════════════════════════════════════════════════════════════════════════════
# verify_all_samples.sh —— 用内核实机验证程序批量跑样张集
#
# 前置：`3fp/build/verify_image_mode.exe` + 同目录 `FFF.Native.dll` + FFmpeg DLL。
#   ⚠ 若 stdout 为空且 exit=127 ⇒ 缺 `FFF.Native.dll`（延迟加载失败），
#     补：cp 3fp/kernel/FFF.Native/x64/Release/FFF.Native.dll 3fp/build/
#
# 用法（Git Bash）：bash 3fp/tools/verify_all_samples.sh
# 输出：`3fp/build/verify_all.txt`（每样张一段，含 GetImageInfo / 状态机 / 位深）
#
# ⚠ 路径陷阱：`"$S\\$f"` 会被多一层转义吞掉 ⇒ 必须写 `"$S"'\'"$f"`（实测见 2026-09-24 记录）。
# ══════════════════════════════════════════════════════════════════════════════
set -u
cd "$(dirname "$0")/../build" || exit 1

S='C:\PLAN\3FCompare\3fp\samples\media'
OUT=verify_all.txt
: > "$OUT"

FILES=(
  "basic\01_srgb_alpha_1920x1080.png"
  "basic\01b_srgb_1920x1080.png"
  "basic\01c_srgb_1920x1080.jpg"
  "meta\02_display_p3_1920x1080.png"
  "meta\03_exif_orientation6.jpg"
  "hdr\04_pq_10bit.avif"
  "hdr\06_hlg.jxl"
  "edge\11a_16bit_rgb48.png"
  "edge\11b_float.exr"
  "edge\09_huge_17000x64.png"
  "edge\09b_boundary_16384x64.png"
  "edge\08a_multipage.tiff"
  "edge\08b_single_256.ico"
  "seq\img001.png"
  "anim\07a_anim.webp"
  "anim\07b_anim.gif"
  "anim\07c_anim.png"
  "avif-progressive\layered.avif"
  "avif-progressive\layered_single_extent.avif"
  "avif-progressive\grid.avif"
  "edge\12_j2k_320x240.jp2"
  "edge\10a_progressive_color.jpg"
  "edge\10b_progressive_gray.jpg"
  "edge\10c_progressive_large.jpg"
)

TOTAL=${#FILES[@]}
BAD=0
for f in "${FILES[@]}"; do
  echo "════════ $f ════════" >> "$OUT"
  timeout 90 ./verify_image_mode.exe "$S"'\'"$f" >> "$OUT" 2>&1
  rc=$?
  echo "  [exit=$rc]" >> "$OUT"
  # 非 0 即这条没过（124 = timeout 杀掉、127 = 缺 DLL 延迟加载失败，都要算红）。
  if [ "$rc" -ne 0 ]; then BAD=$((BAD+1)); fi
done

RAN=$(grep -c '^════' "$OUT")
echo "完成：$RAN/$TOTAL 项，判红 $BAD 项，$(wc -l < "$OUT") 行 ⇒ $(pwd)/$OUT"

# ── 渐进式解码专项断言（不止 exit=0，还要能力字段与呈现数）──
# 分层 AVIF：layeredStillImage=true 且 presented≥2（基底层先上屏、最终层替换）。
# grid AVIF：tileGrid=true 且 presented≥tileCount（逐 tile 渐进合成）。
# progressive JPEG：staticImage=true（FFmpeg mjpeg 完整解出多 scan 文件）。
PGR_BAD=0
section() { awk -v pat="$1" 'index($0, pat){f=1; next} /^════/{f=0} f' "$OUT"; }
L=$(section 'layered.avif')
echo "$L" | grep -q '"layeredStillImage":true' || { echo "  [红] layered.avif 缺 layeredStillImage=true"; PGR_BAD=$((PGR_BAD+1)); }
echo "$L" | grep -q 'event=FirstFramePresented' || { echo "  [红] layered.avif 缺首帧呈现事件"; PGR_BAD=$((PGR_BAD+1)); }
echo "$L" | grep -Eq '\[open\] .*presented=([2-9]|[0-9]{2,})' || { echo "  [红] layered.avif presented<2（应为基底层+最终层两段呈现）"; PGR_BAD=$((PGR_BAD+1)); }
# 单 extent 多层 AVIF：a1lx 是标准信号，不能只靠 iloc extent_count。
LS=$(section 'layered_single_extent.avif')
echo "$LS" | grep -q '"layeredStillImage":true' || { echo "  [红] layered_single_extent.avif 缺 layeredStillImage=true（a1lx 未被识别）"; PGR_BAD=$((PGR_BAD+1)); }
echo "$LS" | grep -q 'event=FirstFramePresented' || { echo "  [红] layered_single_extent.avif 缺首帧呈现事件"; PGR_BAD=$((PGR_BAD+1)); }
echo "$LS" | grep -Eq '\[open\] .*presented=([2-9]|[0-9]{2,})' || { echo "  [红] layered_single_extent.avif presented<2（单 extent 多层未两段呈现）"; PGR_BAD=$((PGR_BAD+1)); }
# JPEG 2000：lowres 首屏 + 全分辨率最终帧，3FP 侧两段式，不改 FFmpeg。
J2K=$(section '12_j2k_320x240.jp2')
echo "$J2K" | grep -q '"staticImage":true' || { echo "  [红] 12_j2k_320x240.jp2 未被判静图"; PGR_BAD=$((PGR_BAD+1)); }
echo "$J2K" | grep -q 'event=FirstFramePresented' || { echo "  [红] 12_j2k_320x240.jp2 缺首帧呈现事件"; PGR_BAD=$((PGR_BAD+1)); }
echo "$J2K" | grep -Eq '\[open\] .*presented=([2-9]|[0-9]{2,})' || { echo "  [红] 12_j2k_320x240.jp2 presented<2（lowres 首屏未呈现）"; PGR_BAD=$((PGR_BAD+1)); }
G=$(section 'grid.avif')
echo "$G" | grep -q '"tileGrid":true' || { echo "  [红] grid.avif 缺 tileGrid=true"; PGR_BAD=$((PGR_BAD+1)); }
echo "$G" | grep -q 'event=FirstFramePresented' || { echo "  [红] grid.avif 缺首帧呈现事件"; PGR_BAD=$((PGR_BAD+1)); }
echo "$G" | grep -Eq '\[open\] .*presented=([3-9]|[0-9]{2,})' || { echo "  [红] grid.avif presented<3（应为首/中/末三次渐进呈现）"; PGR_BAD=$((PGR_BAD+1)); }
for j in 10a_progressive_color 10b_progressive_gray 10c_progressive_large; do
  S=$(section "$j")
  echo "$S" | grep -q '"staticImage":true' || { echo "  [红] $j 未被判静图（mjpeg 解不出多 scan？）"; PGR_BAD=$((PGR_BAD+1)); }
done
# lsel / pitm / 非连续 extent 夹具：这些不进主样张清单，但必须验证
# “显式选择层”不会把合法文件误判为打开失败，且未被选中的层确实没被解。
check_fixture() {
  local name="$1" want="$2"
  local out
  out=$(./verify_image_mode.exe "tmp_formats\\$name" 2>&1)
  echo "$out" | grep -q 'event=FirstFramePresented' || {
    echo "  [红] $name 缺首帧呈现事件"; PGR_BAD=$((PGR_BAD+1)); return; }
  echo "$out" | grep -Eq "\\[open\\] .*presented=$want( |\$)" || {
    echo "  [红] $name presented 不等于 $want"; PGR_BAD=$((PGR_BAD+1)); return; }
  echo "  [绿] $name presented=$want"
}
check_fixture 'layered_lsel1.avif' 1
check_fixture 'layered_lsel0.avif' 1
check_fixture 'layered_lsel_ffff.avif' 2
check_fixture 'layered_pitm_not_last.avif' 2
check_fixture 'layered_noncontiguous.avif' 2
[ "$PGR_BAD" -ne 0 ] && echo "渐进式专项：判红 $PGR_BAD 项"

# 三把牙：子进程退出码必须外泄；跑到的段数必须等于清单条数；**清单为空本身就是红**
# （否则"一条都没跑"会报成"全部通过"）。渐进式专项断言也计入判红。
if [ "$TOTAL" -eq 0 ] || [ "$BAD" -ne 0 ] || [ "$RAN" -ne "$TOTAL" ] || [ "$PGR_BAD" -ne 0 ]; then
  echo "结果：判红（清单 $TOTAL 项，子进程非 0 退出 $BAD 项，实到段数 $RAN，渐进专项红 $PGR_BAD 项）"
  exit 1
fi
echo "结果：判绿（$TOTAL 项全部通过，含渐进式专项断言）"
exit 0
