# BooruWare

**Download, browse and organize booru posts on your own PC, with all their tags, and look at them on your phone too.**

BooruWare is BooruBrowser and BooruFetcher combined into one free Windows program. The **Fetcher** downloads posts from booru sites with their tags. The **Browser** lets you search, favorite and sort them into folders, like being on the site but offline and private. It runs in its own window, so you don't need a web browser.

> ⚠️ **Adults only (18+).** BooruWare can show sexually explicit content. Read the notice at the bottom before you use it.

---

## Features

### Fetcher (downloading)
- **10 sites:** Danbooru, Gelbooru, Rule34, e621, Hypnohub, Safebooru, Realbooru, Censored Booru, Yande.re and Konachan.
- **Tag search with suggestions.** As you type, tags are coloured by type (artist, character, copyright…), and a tag that doesn't exist is flagged.
- **Exact numbers.** You see how many files a search will download before you start.
- **Live preview.** See the posts first and untick the ones you don't want. They turn grey with a red ✕, and BooruWare remembers them the next time you use the same search.
- **Fast and light.** Several files download at once while the next page is already being read. Duplicates are skipped and every site's speed limits are respected.
- **Your favorites:** download your own favorites, or saved pages and links using the browser helper.
- **Tags kept.** Every download keeps all its tags and tag types, and older downloads can be repaired.
- **Safe accounts.** API keys and logins are stored encrypted and never leave your PC.
- **Always on:** content involving minors is filtered out on every site, and this can't be turned off.

### Browser (viewing)
- Search your downloads by tags, just like on the site, with `-tag` to leave tags out and lots more search tricks.
- Show or hide each rating (G S Q E) and each site with one click.
- **Favorites** and your own **folders** (with subfolders). One picture can be in any number of folders.
- **Share a folder.** Export one of your folders as a small `.bwlist` file. A friend loads it and gets the same posts in a folder with the same name.
- Add your own pictures and videos as **Local files**.
- Delete files you don't want (PC only, to the Recycle Bin, always with a confirm click).
- **Themes:** Dark, Light, Same as device, Rule34, e621 and Gelbooru.

### Everything else
- 📱 **Phone access:** browse your library on your phone over your home Wi-Fi, with a QR code to connect, password protection and an encrypted connection. Phones can **only browse**: downloading, deleting and site accounts stay on the PC.
- 🧩 **Addons:** optional extras that are off until you switch them on (the first one is Goon Controller).
- 🔄 **Updates in the app:** one click, and your data is never touched.
- 🪶 **Lightweight:** it stays quietly in the tray when the window is closed.

---

## Download and install

1. Go to [**Releases**](https://github.com/badraccoon404/BooruWare/releases) and download the newest `BooruWare vX.X.zip`.
2. Unzip the **whole** folder somewhere you like (for example `D:\BooruWare`). Don't run it from inside the zip.
3. Double-click **`BooruWare.vbs`**.

The first start takes up to a minute: BooruWare prepares itself and downloads the parts for its window from Microsoft. That only happens once.

**Requirements:** Windows 10 or 11. Everything else it needs is already part of Windows. You need an internet connection for the first start and for downloading.

If nothing opens, run **`BooruWare (debug).bat`**. Its window shows what went wrong, and the same is saved in `data\log.txt`.

---

## Quick start

1. **Welcome.** If BooruBrowser or BooruFetcher is on your PC, BooruWare offers to bring their data over. Then create a password and confirm you're 18+.
2. **Fetcher › Site accounts.** Add your API keys (Gelbooru and Rule34 need one; the page explains where to find it). Press **Save**, then **Test**.
3. **Fetcher › Download.** Pick a site, type a tag, press Enter. Press **Preview** to look first, or **Download** to start.
4. **Browser.** Search, open, ♥ favorite and sort into folders.
5. **Phone (optional).** Go to Settings › Phone & devices and scan the QR code.

The full guide is in **`QUICK START.txt`**, and in the app behind the **?** button.

---

## Coming from BooruBrowser or BooruFetcher?

BooruWare replaces both. On the first start it finds them and copies over:

- **from BooruBrowser:** folders, favorites, settings, password, phone access (and its certificate), addons and thumbnails
- **from BooruFetcher:** site accounts, API keys, blacklists, options and your downloads folder

Your old programs and downloads are **only read, never changed**, and nothing is moved. BooruFetcher's accounts can also be brought over later, in Fetcher › Site accounts. Close BooruBrowser before you start BooruWare, because they use the same ports. BooruWare offers to close it for you.

---

## Your data and privacy

- Everything stays on your PC. BooruWare only talks to the booru sites you download from, to GitHub (to check for updates) and once to Microsoft (for the window parts).
- Your favorites, folders, settings and accounts are kept in the `data` folder. Copy that folder to make a backup.
- API keys are encrypted with your Windows account, so they only work for you on this PC.
- Phone access is off until you switch it on. It only works on your own home network and always asks for your password.

---

## Support

BooruWare is completely free. If you enjoy it, you can support me on **[Throne](https://throne.com/badraccoon404)** ♥ (there's also a Support button in the app).

Questions or problems? Open an [issue](https://github.com/badraccoon404/BooruWare/issues) or email badraccoon404@gmail.com.

---

## Adults only and disclaimer

BooruWare is meant **only for adults** (18 or older, and a legal adult where you live), and only where viewing such content is legal. BooruWare does not host any content. It downloads from sites you choose and shows files on your own computer. Badraccoon404 does not own, host, control or review that content and is not responsible for it. You are responsible for following the rules of the sites you use and the laws where you live. BooruWare is not affiliated with any of these sites.

BooruWare is provided "as is", without warranty of any kind. See [`LICENSE.txt`](LICENSE.txt).

Copyright © 2026 Badraccoon404. All rights reserved.
