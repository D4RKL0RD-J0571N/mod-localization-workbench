"""Builds assets/icon/app.ico (multi-resolution) and assets/icon/app-256.png from assets/icon/icon-master.png.

Usage:  python scripts/make-icon.py

Requires Pillow. The master is a square RGBA PNG (1024 px recommended); sizes are produced with
Lanczos resampling plus a light unsharp mask on the small sizes so 16/24/32 px stay crisp.
"""
from pathlib import Path

from PIL import Image, ImageFilter

REPO_ROOT = Path(__file__).resolve().parent.parent
ICON_DIR = REPO_ROOT / "assets" / "icon"
MASTER = ICON_DIR / "icon-master.png"
ICO_SIZES = [16, 24, 32, 48, 64, 128, 256]


def load_master() -> Image.Image:
    """Loads the master PNG as RGBA and validates that it is square."""
    image = Image.open(MASTER).convert("RGBA")
    if image.width != image.height:
        raise ValueError(f"Master icon must be square, got {image.size}")
    return image


def render_size(master: Image.Image, size: int) -> Image.Image:
    """Downsamples the master to `size` px, sharpening small sizes slightly."""
    resized = master.resize((size, size), Image.Resampling.LANCZOS)
    if size <= 48:
        resized = resized.filter(ImageFilter.UnsharpMask(radius=0.6, percent=90, threshold=2))
    return resized


def main() -> None:
    master = load_master()
    frames = [render_size(master, size) for size in ICO_SIZES]
    ico_path = ICON_DIR / "app.ico"
    frames[-1].save(ico_path, format="ICO", sizes=[(s, s) for s in ICO_SIZES], append_images=frames[:-1])
    render_size(master, 256).save(ICON_DIR / "app-256.png")
    print(f"Wrote {ico_path} ({ico_path.stat().st_size // 1024} KB) with sizes {ICO_SIZES}")


if __name__ == "__main__":
    main()
