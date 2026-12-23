"""Draws icon.ico (needs pillow)."""
from PIL import Image, ImageDraw

im = Image.new("RGBA", (256, 256))
d = ImageDraw.Draw(im)
d.rounded_rectangle((8, 8, 248, 248), 48, fill="#1b1d21", outline="#378add", width=12)
d.line((60, 84, 108, 128, 60, 172), fill="#97c459", width=24, joint="curve")    # prompt
d.line((128, 176, 196, 176), fill="#85b7eb", width=24)                          # cursor
im.save("icon.ico", sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
