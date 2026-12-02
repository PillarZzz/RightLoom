"""Build RightLoom with Windows PowerShell and the system .NET Framework compiler."""

# Portions adapted from ToolFolio, copyright (c) 2026 ToolFolio contributors (MIT).

import base64
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile


HERE = Path(__file__).resolve().parent
BUILD = HERE / "build"
ICON_SIZES = (16, 32, 48, 64, 128, 256)
NET_REFERENCES = (
    "System", "System.Core", "System.Drawing", "System.Windows.Forms", "System.Xaml", "System.Xml",
    "System.Web.Extensions", "WindowsBase", "PresentationCore", "PresentationFramework",
)

# The app and the executable icon use exactly the same WPF drawing from Theme.xaml.
# Render above the target resolution and use WPF's high-quality downsampling.
ICON_RENDERER = r"""
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName PresentationFramework
$stream = [IO.File]::OpenRead($env:RIGHTLOOM_BUILD_THEME)
try { $dictionary = [Windows.Markup.XamlReader]::Load($stream) } finally { $stream.Dispose() }
$mark = $dictionary['AppMark']
foreach ($sizeText in $env:RIGHTLOOM_ICON_SIZES.Split(',')) {
    $size = [int]$sizeText
    $largeSize = 4 * $size
    $surface = New-Object Windows.Media.DrawingVisual
    $dc = $surface.RenderOpen()
    $dc.DrawImage($mark, [Windows.Rect]::new(0, 0, $largeSize, $largeSize))
    $dc.Close()
    $large = [Windows.Media.Imaging.RenderTargetBitmap]::new($largeSize, $largeSize, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $large.Render($surface)
    $surface = New-Object Windows.Media.DrawingVisual
    [Windows.Media.RenderOptions]::SetBitmapScalingMode($surface, [Windows.Media.BitmapScalingMode]::HighQuality)
    $dc = $surface.RenderOpen()
    $dc.DrawImage($large, [Windows.Rect]::new(0, 0, $size, $size))
    $dc.Close()
    $small = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $small.Render($surface)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($small))
    $out = [IO.File]::Create([IO.Path]::Combine($env:RIGHTLOOM_ICON_DIR, ($size.ToString() + '.png')))
    try { $encoder.Save($out) } finally { $out.Dispose() }
}
"""


def framework():
    root = Path(os.environ["WINDIR"]) / "Microsoft.NET"
    for arch in ("Framework64", "Framework"):
        candidate = root / arch / "v4.0.30319"
        if (candidate / "csc.exe").is_file():
            return candidate
    raise FileNotFoundError("Install the Windows .NET Framework 4.8 runtime.")


def make_icon(directory):
    shell = Path(os.environ["WINDIR"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
    env = dict(os.environ, RIGHTLOOM_BUILD_THEME=str(HERE / "Theme.xaml"),
               RIGHTLOOM_ICON_DIR=str(directory),
               RIGHTLOOM_ICON_SIZES=",".join(map(str, ICON_SIZES)))
    command = base64.b64encode(ICON_RENDERER.encode("utf-16-le")).decode("ascii")
    subprocess.run([str(shell), "-NoProfile", "-NonInteractive", "-STA",
                    "-EncodedCommand", command], check=True, env=env)
    images = [(n, (directory / (str(n) + ".png")).read_bytes()) for n in ICON_SIZES]
    offset = 6 + 16 * len(images)
    entries = []
    for size, data in images:
        dimension = size % 256  # ICO encodes 256 as zero.
        entries.append(struct.pack("<4BHHII", dimension, dimension, 0, 0, 1, 32, len(data), offset))
        offset += len(data)
    icon = directory / "RightLoom.ico"
    icon.write_bytes(struct.pack("<HHH", 0, 1, len(images)) + b"".join(entries) +
                     b"".join(data for _, data in images))
    return icon


def compile_exe(output, sources, main, windowed=False, references=()):
    output = Path(output).resolve()
    output.parent.mkdir(parents=True, exist_ok=True)
    runtime = framework()
    with tempfile.TemporaryDirectory(prefix="rightloom-build-") as temporary:
        temp = Path(temporary)
        target = "library" if main is None else ("winexe" if windowed else "exe")
        args = ["/nologo", "/utf8output", "/codepage:65001", "/langversion:5", "/optimize+",
                "/warnaserror+", "/platform:anycpu", "/target:" + target, "/out:" + str(temp / output.name)]
        if main is not None:
            args.append("/main:" + main)

        if windowed:
            args.extend(("/resource:" + str(HERE / "Theme.xaml") + ",RightLoom.Theme.xaml",
                         "/win32manifest:" + str(HERE / "app.manifest"),
                         "/win32icon:" + str(make_icon(temp))))
        for name in NET_REFERENCES:
            dll = runtime / (name + ".dll")
            if not dll.exists():
                dll = runtime / "WPF" / (name + ".dll")
            args.append("/reference:" + str(dll))
        args.extend("/reference:" + str(Path(item).resolve()) for item in references)
        args.extend(str(Path(path).resolve()) for path in sources)
        response = temp / "compile.rsp"
        response.write_text("\n".join('"' + word + '"' for word in args), encoding="utf-8-sig")
        # Native SDK environments can contain stale LIB entries. This managed build
        # passes an explicit path for every assembly reference.
        environment = os.environ.copy()
        environment.pop("LIB", None)
        subprocess.run([str(runtime / "csc.exe"), "/noconfig", "@" + str(response)], check=True, cwd=HERE,
                       env=environment)
        # Retain the last working executable if compilation or copying fails.
        with tempfile.NamedTemporaryFile(dir=output.parent, prefix=output.name + ".",
                                         suffix=".tmp", delete=False) as handle:
            pending = Path(handle.name)
        try:
            shutil.copyfile(temp / output.name, pending)
            os.replace(pending, output)
        finally:
            if pending.exists():
                pending.unlink()
    return output


def compile_app():
    return compile_exe(BUILD / "RightLoom.exe", sorted(HERE.glob("*.cs")), "RightLoom.App", True)


if __name__ == "__main__":
    print(compile_app())
