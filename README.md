> **Note:** This project is no longer actively developed. The code and releases stay available.

# SesameDPI

[![CI](https://github.com/z00mggwp/sesame-dpi/actions/workflows/ci.yml/badge.svg)](https://github.com/z00mggwp/sesame-dpi/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/z00mggwp/sesame-dpi)](https://github.com/z00mggwp/sesame-dpi/releases/latest)

**Opens sites that your provider blocks by reading along. With a real window, without a driver and without administrator rights.**

[Türkçe](README.tr.md) · [Download](https://github.com/z00mggwp/sesame-dpi/releases/latest/download/SesameDPI.exe) (one file, about 130 KB, Windows 10 and 11)

![The gate is open: a stone gate with golden light, and a list of connections with the app and the method for each](docs/open.png)

GoodbyeDPI and zapret are great, but they need a driver, a console window and a line of options that you have to find by trying. SesameDPI does the trying for you.

- **Finds the method itself.** If a connection is cut, it tries the next method at once, on a new connection, and your browser does not notice. What has worked is remembered for each site.
- **Everything, or only what you choose.** Pick sites, pick apps, or both. There are ready lists for Discord, YouTube, Roblox, Wattpad and others. Exceptions are never touched.
- **Shows which app opens what**, and with which method.
- **Encrypted DNS** is built in (Cloudflare, Google or DNS.SB).
- **Tests a site** with every method and tells you in one sentence what is wrong.
- **Leaves nothing behind.** The proxy setting of Windows is put back when you close the gate, and also when the program is killed.

| Choose sites and apps | Test a site |
|---|---|
| ![Two lists, one for sites and one for apps](docs/choose.png) | ![Every method with its result](docs/test.png) |

With [Scoop](https://scoop.sh):

```
scoop bucket add z00 https://github.com/z00mggwp/scoop-bucket
scoop install z00/sesame-dpi
```

## Use

1. Download [`SesameDPI.exe`](https://github.com/z00mggwp/sesame-dpi/releases/latest/download/SesameDPI.exe) and start it. The file is not signed, so Windows may ask: *More info*, then *Run anyway*.
2. Click the gate.

Closing the window leaves it running next to the clock. Programs that do not look at the proxy of Windows can be started through the gate with the button on the page *Sites and apps*, or you set `127.0.0.1:8881` (HTTP or SOCKS5) in them.

```
SesameDPI --tray           start in the corner, with the gate open
SesameDPI --proxy [PORT]   only the proxy, without a window
SesameDPI --test SITE      try all methods with a site
SesameDPI --repair         put the proxy setting of Windows back
```

## How it works

When a browser opens `https://example.com`, its first message contains the name of the site in plain text. Some providers read it and cut the connection. SesameDPI is a small proxy on your own computer that sends this one message in a different, still valid form:

| Method | What it does |
|---|---|
| Split | two packets, cut in the middle of the name |
| TLS records | one packet, but the message is in two TLS records |
| Wrong order | the first packet gets lost on purpose and arrives after the second |
| TLS records + wrong order | both |
| Small pieces | the name in pieces of three letters |
| TLS records + small pieces | both |

Everything after that is passed on as it is. Nothing is decrypted, and no certificate is installed.

## What it cannot do

- It is **not a VPN**. Your address stays visible, and your provider still sees which addresses you connect to.
- It cannot open sites that are blocked **by their address**, or a provider that puts all pieces together again. It tells you so instead of loading forever.
- **UDP does not go through it.** Voice chat in Discord and most games use UDP. For those you need a driver, as in GoodbyeDPI or zapret.
- "Wrong order" was tested for not harming anything, over the real internet. Whether it helps depends on the provider.

It was tested against pretended providers that read along (see [`tests/Tests.cs`](tests/Tests.cs)), not against yours. If it does not work for you, please [tell what the test page says](https://github.com/z00mggwp/sesame-dpi/issues/new/choose).

What you may open is decided by the law where you live.

## Build

No SDK is needed. The compiler is part of Windows:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -Tests
build\tests.exe
```

[MIT](LICENSE) · [Contributing](CONTRIBUTING.md) · [Changes](CHANGELOG.md)
