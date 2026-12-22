# -*- coding: utf-8 -*-
"""生成零件模板库 Add-in 的图标集（PIL 构建工具，非运行时依赖）。

输出：
  <Addin>/bin/icons/btn_*.png       紧凑透明按钮图标（20x20 RGBA）
  <Addin>/bin/icons/plugin_tab.bmp  CreateTaskpaneView2 回退图标（16x18，16 色，白色透明）
  <Addin>/bin/icons/plugin_20.png   CreateTaskpaneView3 多尺寸图标（20/32/40/64/96/128）
  ... plugin_128.png                256 色，灰色 (192,192,192) 透明
  <Addin>/bin/icons/plugin_16.png   注册表 Icon Path 用的 16x16 RGBA 图标
  <Addin>/bin/icons/plugin_menu.bmp 菜单图标（16x16，256 色，白色透明）
  <Addin>/bin/icons/plugin.bmp      通用 32x32 BMP
  <Addin>/bin/icons/plugin.ico      多尺寸 ICO
  tools/icons_preview.png           检查用预览
"""
import math
import os

from PIL import Image, ImageDraw

SS = 4
C = 192
BUTTON_SZ = 20

ROOT = r"D:\09-功能测试（临时文件）\SW插件研究\02-模板库服务\addin\SwTplAddin\bin\icons"
PREVIEW = r"D:\AI\MCP\SwDotNetCtrl-Mcp\tools\icons_preview.png"
os.makedirs(ROOT, exist_ok=True)

BLUE = (37, 99, 235, 255)
BLUE_D = (29, 78, 216, 255)
BLUE_L = (147, 197, 253, 255)
BLUE_XL = (219, 234, 254, 255)
GREEN = (22, 163, 74, 255)
GREEN_L = (187, 247, 208, 255)
ORANGE = (234, 88, 12, 255)
ORANGE_L = (254, 215, 170, 255)
RED = (220, 38, 38, 255)
RED_L = (254, 202, 202, 255)
AMBER = (217, 119, 6, 255)
AMBER_L = (253, 230, 138, 255)
SLATE = (71, 85, 105, 255)
SLATE_L = (226, 232, 240, 255)
CYAN = (8, 145, 178, 255)
CYAN_L = (165, 243, 252, 255)
WHITE = (255, 255, 255, 255)
GRAY_KEY = (192, 192, 192)


def canvas():
    im = Image.new("RGBA", (C, C), (0, 0, 0, 0))
    return im, ImageDraw.Draw(im)


def bg(d, color):
    """按钮图标不再绘制整块底色：透明背景更像原生工具栏图标。"""
    del d, color


def finish_button(im):
    """按实际内容裁切后缩放到 20x20，保留 1px 边距，避免小按钮里显得臃肿。"""
    bbox = im.getbbox()
    if not bbox:
        return Image.new("RGBA", (BUTTON_SZ, BUTTON_SZ), (0, 0, 0, 0))
    crop = im.crop(bbox)
    inner = BUTTON_SZ - 2
    scale = min(inner / crop.width, inner / crop.height)
    size = (max(1, int(round(crop.width * scale))),
            max(1, int(round(crop.height * scale))))
    crop = crop.resize(size, Image.LANCZOS)
    out = Image.new("RGBA", (BUTTON_SZ, BUTTON_SZ), (0, 0, 0, 0))
    out.paste(crop, ((BUTTON_SZ - size[0]) // 2,
                     (BUTTON_SZ - size[1]) // 2), crop)
    return out


def arrow_head(d, tip, ang, size, color):
    a1, a2 = ang + math.pi - 0.55, ang + math.pi + 0.55
    p1 = (tip[0] + size * math.cos(a1), tip[1] + size * math.sin(a1))
    p2 = (tip[0] + size * math.cos(a2), tip[1] + size * math.sin(a2))
    d.polygon([tip, p1, p2], fill=color)


def icon_open():
    """打开副本：文档页 + 向右上飞出的箭头。"""
    im, d = canvas(); bg(d, BLUE_XL)
    d.rounded_rectangle([36, 40, 120, 156], radius=10, fill=WHITE, outline=BLUE, width=9)
    for y in (70, 92, 114):
        d.line([54, y, 104, y], fill=BLUE, width=8)
    d.line([96, 112, 166, 36], fill=ORANGE, width=19)
    arrow_head(d, (166, 36), math.atan2(-76, 70), 40, ORANGE)
    return finish_button(im)


def icon_apply():
    """应用改参：绿色圆 + 白色勾。"""
    im, d = canvas(); bg(d, GREEN_L)
    d.ellipse([30, 30, 162, 162], fill=GREEN)
    d.line([58, 100, 86, 132, 140, 64], fill=WHITE, width=23, joint="curve")
    return finish_button(im)


def icon_locate():
    """定位尺寸：靶心 + 十字准心。"""
    im, d = canvas(); bg(d, BLUE_XL)
    d.ellipse([26, 26, 166, 166], outline=BLUE, width=17)
    d.ellipse([62, 62, 130, 130], outline=BLUE_D, width=13)
    d.ellipse([86, 86, 106, 106], fill=ORANGE)
    for a, b in [((96, 6), (96, 34)), ((96, 158), (96, 186)),
                 ((6, 96), (34, 96)), ((158, 96), (186, 96))]:
        d.line([a, b], fill=BLUE, width=11)
    return finish_button(im)


def icon_undo():
    """撤销：橙色回转箭头。"""
    im, d = canvas(); bg(d, ORANGE_L)
    d.arc([28, 28, 164, 164], start=55, end=335, fill=ORANGE, width=23)
    d.line([34, 124, 68, 124], fill=ORANGE, width=23)
    arrow_head(d, (34, 124), math.pi, 42, ORANGE)
    return finish_button(im)


def icon_save():
    """保存副本：蓝色软盘。"""
    im, d = canvas(); bg(d, BLUE_XL)
    d.rounded_rectangle([24, 24, 168, 168], radius=14, fill=BLUE)
    d.rounded_rectangle([58, 30, 132, 86], radius=7, fill=WHITE)
    d.rectangle([124, 36, 140, 70], fill=SLATE)
    d.rectangle([46, 108, 146, 158], fill=WHITE)
    for y in (122, 136, 150):
        d.line([58, y, 134, y], fill=SLATE_L, width=8)
    return finish_button(im)


def icon_close():
    """关闭副本：红色圆 + 白叉。"""
    im, d = canvas(); bg(d, RED_L)
    d.ellipse([30, 30, 162, 162], fill=RED)
    d.line([62, 62, 130, 130], fill=WHITE, width=24)
    d.line([130, 62, 62, 130], fill=WHITE, width=24)
    return finish_button(im)


def icon_refresh():
    """刷新列表：蓝色循环双箭头。"""
    im, d = canvas(); bg(d, BLUE_XL)
    d.arc([32, 32, 160, 160], start=38, end=205, fill=BLUE, width=20)
    d.arc([32, 32, 160, 160], start=218, end=385, fill=BLUE, width=20)
    arrow_head(d, (40, 140), math.atan2(-16, 52) + math.pi, 36, BLUE)
    arrow_head(d, (152, 52), math.atan2(16, -52) + math.pi, 36, BLUE)
    return finish_button(im)


def icon_drawing():
    """打开图纸：带折角与尺寸线的蓝图。"""
    im, d = canvas(); bg(d, CYAN_L)
    d.rounded_rectangle([32, 22, 160, 170], radius=8, fill=WHITE, outline=CYAN, width=9)
    d.polygon([(122, 22), (160, 22), (160, 60)], fill=CYAN_L)
    d.line([122, 28, 154, 60], fill=CYAN, width=7)
    for y in (88, 114, 140):
        d.line([50, y, 142, y], fill=CYAN, width=8)
    return finish_button(im)


def icon_diff():
    """差异检查：左右两个文档 + 中间对比分隔。"""
    im, d = canvas(); bg(d, AMBER_L)
    d.rounded_rectangle([16, 48, 80, 144], radius=8, fill=WHITE, outline=BLUE, width=8)
    d.rounded_rectangle([112, 48, 176, 144], radius=8, fill=WHITE, outline=SLATE, width=8)
    for y in (72, 96, 120):
        d.line([28, y, 68, y], fill=BLUE, width=7)
        d.line([124, y, 164, y], fill=SLATE_L, width=7)
    d.line([96, 28, 96, 164], fill=AMBER, width=9)
    return finish_button(im)


def icon_sync():
    """应用2D同步：上下双向箭头（同步语义）。"""
    im, d = canvas(); bg(d, GREEN_L)
    d.line([36, 68, 156, 68], fill=GREEN, width=20)
    arrow_head(d, (156, 68), 0, 40, GREEN)
    d.line([156, 124, 36, 124], fill=GREEN, width=20)
    arrow_head(d, (36, 124), math.pi, 40, GREEN)
    return finish_button(im)


def icon_saveas():
    """另存：软盘 + 铅笔。"""
    im, d = canvas(); bg(d, AMBER_L)
    d.rounded_rectangle([20, 26, 126, 150], radius=12, fill=BLUE)
    d.rounded_rectangle([50, 34, 102, 80], radius=6, fill=WHITE)
    d.rectangle([44, 104, 108, 142], fill=WHITE)
    d.line([102, 142, 170, 74], fill=AMBER, width=18)
    d.polygon([(170, 74), (184, 50), (156, 62)], fill=SLATE)
    return finish_button(im)


def icon_folder():
    """选择文件夹：经典文件夹。"""
    im, d = canvas(); bg(d, AMBER_L)
    d.polygon([(20, 56), (80, 56), (96, 78), (172, 78), (172, 150), (20, 150)], fill=AMBER)
    d.polygon([(20, 56), (80, 56), (96, 78), (20, 78)], fill=(251, 191, 36, 255))
    return finish_button(im)


def icon_savetofolder():
    """另存到文件夹：文件夹 + 向下进入箭头。"""
    im, d = canvas(); bg(d, GREEN_L)
    d.polygon([(16, 38), (72, 38), (88, 60), (168, 60), (168, 116), (126, 116),
               (126, 104), (168, 104), (168, 156), (16, 156)], fill=AMBER)
    d.line([92, 76, 92, 138], fill=GREEN, width=21)
    arrow_head(d, (92, 142), math.pi / 2, 40, GREEN)
    return finish_button(im)


def icon_manage():
    """管理：蓝色齿轮，表示模板与图纸台账维护。"""
    im, d = canvas(); bg(d, SLATE_L)
    d.ellipse([32, 32, 160, 160], fill=SLATE)
    for angle in range(0, 360, 45):
        a = math.radians(angle)
        x1 = 96 + 42 * math.cos(a)
        y1 = 96 + 42 * math.sin(a)
        x2 = 96 + 66 * math.cos(a)
        y2 = 96 + 66 * math.sin(a)
        d.line([x1, y1, x2, y2], fill=SLATE, width=20)
    d.ellipse([70, 70, 122, 122], fill=WHITE)
    return finish_button(im)


def icon_thumb():
    """缩略图：相框 + 山与太阳，表示从 SolidWorks 获取零件视图图片。"""
    im, d = canvas(); bg(d, CYAN_L)
    d.rounded_rectangle([18, 40, 174, 152], radius=14, fill=WHITE, outline=CYAN, width=11)
    d.ellipse([112, 60, 148, 96], fill=AMBER)
    d.polygon([(28, 142), (78, 90), (110, 122), (140, 100), (164, 142)], fill=BLUE_L)
    return finish_button(im)


BUTTONS = {
    "btn_manage": icon_manage,
    "btn_thumb": icon_thumb,
    "btn_open": icon_open,
    "btn_apply": icon_apply,
    "btn_locate": icon_locate,
    "btn_undo": icon_undo,
    "btn_save": icon_save,
    "btn_close": icon_close,
    "btn_refresh": icon_refresh,
    "btn_drawing": icon_drawing,
    "btn_diff": icon_diff,
    "btn_sync": icon_sync,
    "btn_saveas": icon_saveas,
    "btn_folder": icon_folder,
    "btn_savetofolder": icon_savetofolder,
}


def draw_plugin_cube(d, boxed):
    if boxed:
        d.rounded_rectangle([0, 0, C, C], radius=46, fill=BLUE)
    top = [(96, 18), (166, 56), (96, 94), (26, 56)]
    left = [(26, 56), (96, 94), (96, 158), (26, 120)]
    right = [(166, 56), (96, 94), (96, 158), (166, 120)]
    d.polygon(top, fill=BLUE_L)
    d.polygon(left, fill=(59, 130, 246, 255))
    d.polygon(right, fill=BLUE_D)
    for path in (top, left, right):
        d.line(path + [path[0]], fill=WHITE, width=5, joint="curve")
    # 层叠线：表示“库”
    d.line([24, 168, 96, 190, 168, 168], fill=WHITE, width=9, joint="curve")


def plugin_rgba(size, boxed=False):
    if isinstance(size, (tuple, list)):
        width, height = int(size[0]), int(size[1])
    else:
        width = height = int(size)
    im, d = canvas()
    draw_plugin_cube(d, boxed)
    return im.resize((width, height), Image.LANCZOS)


def palette_colors(first, count=256):
    """固定调色板：首色为透明键，其余为透明键→深蓝渐变。"""
    colors = [tuple(first)]
    for i in range(1, count):
        t = (i - 1) / float(count - 2 if count > 2 else 1)
        colors.append((
            int(round(first[0] + (BLUE_D[0] - first[0]) * t)),
            int(round(first[1] + (BLUE_D[1] - first[1]) * t)),
            int(round(first[2] + (BLUE_D[2] - first[2]) * t)),
        ))
    return colors


def palette_image(first, count=256):
    pal = Image.new("P", (1, 1))
    data = [v for color in palette_colors(first, count) for v in color]
    pal.putpalette(data)
    return pal


def save_palette_bmp(rgb, first, path):
    rgb.quantize(palette=palette_image(first), dither=Image.NONE).save(path, format="BMP")


def save_palette_png(rgb, first, path):
    rgb.quantize(palette=palette_image(first), dither=Image.NONE).save(path, format="PNG")


def save_bmp4(rgb, first, path):
    """写 4-bit BMP：SolidWorks CreateTaskpaneView2 明确要求 16 色位图。"""
    colors = palette_colors(first, 16)
    pal = palette_image(first, 16)
    indexed = rgb.quantize(palette=pal, dither=Image.NONE)
    width, height = indexed.size
    stride = ((width + 1) // 2 + 3) // 4 * 4
    pixel_bytes = bytearray(stride * height)
    for y in range(height):
        src_row = height - 1 - y  # BMP 自下而上存储
        for x in range(width):
            value = indexed.getpixel((x, src_row)) & 0x0F
            offset = y * stride + x // 2
            if x % 2 == 0:
                pixel_bytes[offset] |= value << 4
            else:
                pixel_bytes[offset] |= value

    dib = bytearray()
    dib += (40).to_bytes(4, "little")
    dib += width.to_bytes(4, "little", signed=True)
    dib += height.to_bytes(4, "little", signed=True)
    dib += (1).to_bytes(2, "little")
    dib += (4).to_bytes(2, "little")
    dib += (0).to_bytes(4, "little")
    dib += len(pixel_bytes).to_bytes(4, "little")
    dib += (0).to_bytes(4, "little")
    dib += (0).to_bytes(4, "little")
    dib += (16).to_bytes(4, "little")
    dib += (16).to_bytes(4, "little")

    palette = bytearray()
    for r, g, b in colors:
        palette += bytes((b, g, r, 0))

    file_size = 14 + len(dib) + len(palette) + len(pixel_bytes)
    header = bytearray()
    header += b"BM"
    header += file_size.to_bytes(4, "little")
    header += (0).to_bytes(2, "little")
    header += (0).to_bytes(2, "little")
    header += (14 + len(dib) + len(palette)).to_bytes(4, "little")

    with open(path, "wb") as handle:
        handle.write(header)
        handle.write(dib)
        handle.write(palette)
        handle.write(pixel_bytes)


def composite_on(icon, key):
    bgim = Image.new("RGB", icon.size, key)
    bgim.paste(icon, (0, 0), icon)
    return bgim


imgs = {}
for name, fn in BUTTONS.items():
    img = fn()
    img.save(os.path.join(ROOT, name + ".png"))
    imgs[name] = img

# 插件主图标：RGBA/ICO 用满幅蓝色方块，Add-in Manager 注册表用 16x16 透明版。
plugin = plugin_rgba(48, boxed=True)
imgs["plugin"] = plugin
plugin.save(os.path.join(ROOT, "plugin.png"))
plugin.save(os.path.join(ROOT, "plugin.ico"),
            format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48)])
plugin_rgba((16, 16), boxed=True).save(os.path.join(ROOT, "plugin_16.png"))

# CreateTaskpaneView3：六个尺寸，256 色，灰色透明键。
for size in (20, 32, 40, 64, 96, 128):
    icon = plugin_rgba((size, size), boxed=False)
    save_palette_png(composite_on(icon, GRAY_KEY), GRAY_KEY,
                     os.path.join(ROOT, "plugin_%d.png" % size))

# CreateTaskpaneView2 回退：16x18，16 色，白色透明键。
tab_icon = plugin_rgba((16, 18), boxed=False)
save_bmp4(composite_on(tab_icon, (255, 255, 255)), (255, 255, 255),
          os.path.join(ROOT, "plugin_tab.bmp"))

# 菜单图标：16x16，256 色，白色透明键。
menu_icon = plugin_rgba((16, 16), boxed=False)
save_palette_bmp(composite_on(menu_icon, (255, 255, 255)), (255, 255, 255),
                 os.path.join(ROOT, "plugin_menu.bmp"))

# 通用 32x32 BMP（非 TaskPane 专用，保留向后兼容）。
generic = plugin_rgba((32, 32), boxed=True)
save_palette_bmp(composite_on(generic, (255, 255, 255)), (255, 255, 255),
                 os.path.join(ROOT, "plugin.bmp"))

# 预览拼图：按钮按 20x20 原始尺寸放大展示，插件图标展示实际多尺寸效果。
order = list(BUTTONS.keys()) + ["plugin", "plugin_20", "plugin_32", "plugin_40",
                               "plugin_64", "plugin_96", "plugin_128"]
cell, cols = 72, 7
rows = (len(order) + cols - 1) // cols
sheet = Image.new("RGB", (cols * cell, rows * cell), (245, 247, 250))
sd = ImageDraw.Draw(sheet)
for i, name in enumerate(order):
    x, y = (i % cols) * cell, (i // cols) * cell
    if name in imgs:
        tile = imgs[name].resize((48, 48), Image.LANCZOS).convert("RGBA")
    else:
        tile = Image.open(os.path.join(ROOT, name + ".png")).convert("RGBA")
        tile = tile.resize((48, 48), Image.LANCZOS)
    sheet.paste(tile, (x + 12, y + 4), tile)
    sd.text((x + 4, y + 54), name.replace("btn_", ""), fill=(30, 41, 59))
sheet.save(PREVIEW)

print("icons ->", ROOT)
print("preview ->", PREVIEW)
print("buttons:", len(BUTTONS), "taskpane sizes:", [20, 32, 40, 64, 96, 128])
