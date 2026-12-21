<p align="center">
  <img src="icon.svg" width="110" alt="BooruWare logo">
</p>

<h1 align="center">BooruWare</h1>

<p align="center">
  <b>Download, browse and organize booru posts with all their tags, right on your own PC (and on your phone).</b><br>
  BooruFetcher + BooruBrowser in one program &bull; Free &bull; Windows 10 / 11 &bull; nothing to install
</p>

<p align="center">
  <a href="https://github.com/badraccoon404/BooruWare/releases/latest"><img src="https://img.shields.io/github/v/release/badraccoon404/BooruWare?label=download&color=ff5f8f" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-8a6bff" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/price-free-4fd08a" alt="Free">
  <a href="https://throne.com/badraccoon404"><img src="https://img.shields.io/badge/support-Throne-ff5f8f" alt="Support on Throne"></a>
  <a href="https://github.com/badraccoon404/BooruWare-Android/releases/latest"><img src="https://img.shields.io/github/v/release/badraccoon404/BooruWare-Android?label=android%20app&color=4fd08a" alt="Android app"></a>
</p>

> [!WARNING]
> **18+ only.** BooruWare can download and show sexually explicit content and is meant for adults only. Only use it where viewing and downloading adult content is legal, and follow the rules of the sites you use. You are responsible for what you download, view and share. See the full [disclaimer](#disclaimer).

---

## Contents

- [What it does](#what-it-does)
- [Supported sites](#supported-sites)
- [Download and install](#download-and-install)
- [Coming from BooruFetcher or BooruBrowser?](#coming-from-boorufetcher-or-boorubrowser)
- [Your first download](#your-first-download)
- [Preview: pick what you want](#preview-pick-what-you-want)
- [Accounts and API keys](#accounts-and-api-keys)
- [Favorites](#favorites)
- [Browsing and searching](#browsing-and-searching)
- [Folders, sharing and deleting](#folders-sharing-and-deleting)
- [Phone and other devices](#phone-and-other-devices)
- [Encryption](#encryption)
- [Themes and addons](#themes-and-addons)
- [Where your data lives](#where-your-data-lives)
- [Updating](#updating)
- [Troubleshooting](#troubleshooting)
- [Privacy and safety](#privacy-and-safety)
- [Support the project](#support-the-project)
- [Disclaimer](#disclaimer)
- [License](#license)

---

## What it does

BooruWare has two parts. You switch between them at the top of the sidebar:

**📥 Fetcher: download**
- **Download by tags.** Include and leave-out tags are shown as coloured pills, with **suggestions as you type** straight from the site.
- **Exact numbers.** You see exactly how many files will be downloaded before you start, and **Estimate size** tells you how much disk space they need.
- **Live preview.** See the posts as a grid first, and **untick** the ones you don't want. BooruWare remembers them for that search.
- **Fast and light.** Several files download at once (you choose how many), while the next page is already being read. Rate limits are respected, and BooruWare slows down when a site asks.
- **Your favorites** from any supported site, or every post from saved pages and lists of links.
- **All tags saved with every file**, including tag types, plus **Repair tags** for older downloads.
- **Related posts stay together** in random order: parent and child posts (and e621 pools) get one random spot, in post order.
- **Blacklists**, ratings, file types, original quality or smaller versions.
- **Built-in safety filter.** Content involving minors is always blocked and can't be turned off.

**🖼️ Browser: browse**
- **Your collection, like a booru site.** A fast thumbnail grid with pages or endless scroll.
- **Search by tags.** Include, exclude, "any of", wildcards, tag types, ratings, file types and sites.
- **Rating and site toggles** to show or hide them with one click.
- **Favorites and your own folders.** A picture can be in any number of folders, and nothing is copied or moved on disk.
- **📤 Share a folder.** Send a friend a tiny list file, and they get the same posts in a folder with the same name.
- **Your own non-booru files** can be added too.

**✨ And also**
- **📱 Phone access** over your own home Wi-Fi, with a password, HTTPS and a QR code, in the browser or in the **[Android app](https://github.com/badraccoon404/BooruWare-Android/releases/latest)**. Phones can **only browse**, never download or delete.
- **🎨 Themes:** Dark, Light, Same as device, and the site themes **Rule34**, **e621** and **Gelbooru**.
- **🧩 Addons** such as **Goon Controller**, now with optional **subliminals** (spiral overlay and flashes), and **Get Real** for Redgifs and Hypnotube.
- **🪟 Its own window**, so no web browser is needed. It runs quietly in the tray.
- **🔄 One-click updates**, a **quickstart guide** and a built-in **help and troubleshooting** page.

---

## Supported sites

| Site | Account needed? | Favorites | Tag types | Notes |
|---|---|---|---|---|
| **Danbooru** | Optional (username + API key) | ✅ | ✅ | Gold / Platinum accounts can search more tags at once |
| **e621** | Optional (username + API key) | ✅ | ✅ | |
| **Gelbooru** | **Yes** (user ID + API key) | Via browser helper | ✅ | |
| **Rule34** | **Yes** (user ID + API key) | Via browser helper | ✅ (slower) | |
| **Hypnohub** | No | ✅ (user ID) | ✅ | |
| **Safebooru** | No | ✅ (user ID) | ✅ | |
| **yande.re** | No | ✅ (username) | ✅ | |
| **Konachan** | No | ✅ (username) | ✅ | |
| **Realbooru** | No | ✅ (user ID) | ❌ | Slower: the site has no API, so BooruWare reads its pages |
| **Censoredbooru** | No | ✅ (user ID) | ❌ | Slower: the site has no API, so BooruWare reads its pages |

> BooruWare is not affiliated with any of these sites.

---

## Download and install

**You need:** Windows 10 or 11, and an internet connection the first time. Everything else BooruWare needs is already part of Windows.

1. Go to the [**latest release**](https://github.com/badraccoon404/BooruWare/releases/latest) and download **`BooruWare vX.X.zip`** (under *Assets*).
2. **Unblock the zip** (recommended): right-click the zip &rarr; **Properties** &rarr; tick **Unblock** at the bottom &rarr; **OK**.
   *This stops Windows from showing a security warning every time you start the program.*
3. **Extract** the zip into a folder of your choice, for example `D:\Programs\BooruWare`.
   *Don't run it from inside the zip, and avoid `C:\Program Files`. BooruWare needs to be able to update its own files and keep its `data` folder.*
4. Double-click **`BooruWare.vbs`**. The very first start can take up to a minute, while BooruWare prepares itself and downloads the parts for its window from Microsoft. That only happens once. It also makes **`BooruWare.exe`** in the folder (replacing `BooruWare.vbs`) and adds BooruWare to the Start menu, so from then on you can start it like any other program and pin it to the taskbar.
5. **Create a password.** It protects BooruWare, also on this PC. Don't want to type it every time? Switch on *Remember this device* in *Settings &rarr; Password & sign-in* and choose for how many days.
6. Confirm that you are 18 or older. The **quickstart guide** then walks you through the rest, and you can open it again any time with the **?** button. There's also **`QUICK START.txt`** in the folder.

<details>
<summary><b>Windows says "Windows protected your PC" or shows a security warning</b></summary>

This happens with programs downloaded from the internet that aren't from a big company. Unblocking the zip (step 2) prevents it. Otherwise click **More info &rarr; Run anyway** (or **Open**). BooruWare is plain, readable code: you can open `BooruWare.ps1`, the files in `engine\` and the files in `web\` in Notepad and read every line.
</details>

<details>
<summary><b>Why is there a .bat file as well?</b></summary>

`BooruWare (debug).bat` starts the same program, but keeps a console window open. Use it only if BooruWare doesn't start. The console then shows the error.
</details>

<details>
<summary><b>I closed the window. Is it still running?</b></summary>

Yes. BooruWare keeps running in the system tray (by the clock, maybe behind the **^** arrow), so it opens instantly next time and phones can keep using it. Click the icon to open the window again, or right-click it &rarr; **Exit BooruWare** to close it completely. If a download is still running, BooruWare asks first.
</details>

---

## Coming from BooruFetcher or BooruBrowser?

BooruWare **replaces both**. On the first start it looks for them and offers to bring everything over with one click (**Bring it over**):

| From | What comes along |
|---|---|
| 🖼️ **BooruBrowser** | Folders, favorites, settings, password, phone access (and its certificate, so phones keep working), addons and narrators, and thumbnails |
| 📥 **BooruFetcher** | Site accounts and API keys, blacklists, options and your downloads folder |

- Your old programs and downloads are **only read, never changed**, and nothing is moved. Keep the old programs as a backup until you're happy.
- Downloads made with BooruFetcher work as they are. BooruWare writes files in exactly the same way.
- BooruFetcher's accounts can also be brought over later, in **Fetcher &rarr; Site accounts**.
- BooruBrowser and BooruWare use the same ports, so they can't run at the same time. BooruWare offers to close BooruBrowser for you.

---

## Your first download

1. **Switch to Fetcher** at the top of the sidebar.
2. **Choose a folder** under **Save into**, or make one with **＋ New** (one per artist, character or theme). Without one, downloads go into a `Downloads` folder next to the program. Want them somewhere else? Add your own folder in *Settings &rarr; Library*.
3. **Pick a site**, type a tag and press **Enter**. It shows up as a coloured pill (artist, character, copyright…), and a dashed outline means the site has no tag with that name. Add tags under **Leave out** the same way.
4. Tick the **ratings** and **file types** you want and set **How many**. The big number shows **exactly how many files will be downloaded**. Posts you already have, unticked posts and filtered posts are left out.
5. Press **Download**. New files show up in the Browser when it's done.

Tip: press **Estimate size** first to see how much disk space the files need. Under **Options** you can choose **Files at once** (3 by default, up to 8) and **Wait between downloads**.

---

## Preview: pick what you want

Not sure what a search will bring? Press **Preview**.

- All matching posts appear as a grid. Click one to look at it bigger, with its tags.
- **Click a post to untick it.** It turns grey with a red ✕ and a **WON'T DOWNLOAD** label. Click it again to tick it back.
- Unticked posts are **remembered for that search** (same site and tags). The next time you search for it, those posts are already unticked, and that also counts for a normal Download.
- Posts you already have are marked, and the numbers at the top show exactly what will be downloaded and why the rest is skipped.
- The preview's **Download** button downloads the **whole search** except the unticked posts, not just the posts you scrolled past.

In the big viewer: <kbd>&larr;</kbd> <kbd>&rarr;</kbd> next / previous, <kbd>X</kbd> tick / untick, <kbd>Esc</kbd> close.

---

## Accounts and API keys

Most sites work without an account. You add accounts in **Fetcher &rarr; Site accounts**, press **Save** and then **Test** to check them. **Dots in the key box mean a key is saved.**

| Site | What to enter | Where to find it |
|---|---|---|
| Danbooru | Username + API key | *My Account* &rarr; *API Key* &rarr; View / Generate |
| e621 | Username + API key | *Account / Settings* &rarr; *Manage API Access* |
| Gelbooru | User ID + API key | [Account Options](https://gelbooru.com/index.php?page=account&s=options) &rarr; *API Access Credentials* |
| Rule34 | User ID + API key | [Account Options](https://rule34.xxx/index.php?page=account&s=options) &rarr; *API Access Credentials* |
| Hypnohub, Safebooru, Realbooru, Censoredbooru | User ID (for favorites only) | The number at the end of your profile page's address (`id=...`) |
| yande.re, Konachan | Username (for favorites only) | - |

Tip: for Gelbooru and Rule34 you can paste the whole `&api_key=...&user_id=...` line the site gives you, and BooruWare splits it up by itself.

> [!IMPORTANT]
> 🔒 Your API keys are stored **encrypted** in `data\accounts.json`, locked to your Windows account. They only work for you on this PC, and they are **never** sent to the page or to phones.

---

## Favorites

Choose **My favorites** on the Download page. Your tags then work as filters on your favorites.

**Rule34 and Gelbooru** don't let programs read favorites pages. For those, choose **Saved pages / links** and press **Copy browser helper**:

1. Open your favorites page in your normal browser (logged in).
2. Press **F12**, click the **Console** tab, paste and press **Enter**. *(Chrome / Edge may ask you to type `allow pasting` first.)*
3. The helper reads all your favorites pages and saves a `.txt` list of post numbers to your Downloads folder.
4. In BooruWare, press **Load files…** and pick that file.

The helper only reads your favorites pages and saves a list of numbers. It does nothing else.

---

## Browsing and searching

Switch to **Browser** and type tags in the search box in the sidebar, right above **Tags** (at the top of the screen on phones). Suggestions appear as you type, coloured by type.

| Type this | To get |
|---|---|
| `red_hair smile` | posts with both tags |
| `-smile` | leave out posts with this tag |
| `~cat_ears ~fox_ears` | posts with at least one of these |
| `*_eyes` | wildcard: any tag ending in "_eyes" |
| `artist:name` | a tag of that type (also `character:`, `copyright:`, `circle:`, `species:`, `meta:`) |
| `rating:e` | `e` explicit, `q` questionable, `s` safe, `g` general. Several: `rating:q,e` |
| `type:video` | `video`, `gif`, `image` or `animated` |
| `site:danbooru` | only that site. Several: `site:rule34,e621`. `-site:e621` leaves one out. `site:local` = your own files |
| `fav:yes` | only favorites (`fav:no` for the rest) |
| `infolder:no` | posts not sorted into any folder yet |
| `order:random` | also `added`, `added_asc`, `id`, `id_asc` |

- The **G S Q E** buttons show or hide ratings, and the **Sites** list in the sidebar shows or hides sites. <kbd>Ctrl</kbd>+click or right-click one to show only that one.
- Click a picture to open it. <kbd>&larr;</kbd> <kbd>&rarr;</kbd> go to the previous / next one, <kbd>F</kbd> makes it a favorite, <kbd>Esc</kbd> closes it.
- **Zoom:** click the picture or use the mouse wheel, and drag to move around. Click again (or press <kbd>0</kbd>) to zoom out. On phones and tablets: pinch, drag with one finger, double-tap to zoom in, and tap once to zoom out.
- Optional: add folders with **your own pictures and videos** in *Settings &rarr; Library &rarr; Your own files*. They show up as **Local files**.

---

## Folders, sharing and deleting

- **♥ Favorites:** press **&hearts;** in the viewer or on a selection, or <kbd>F</kbd>.
- **📁 Folders:** make them with **＋** in the sidebar. Drag pictures onto a folder, or select them and use **Add to folder**. A picture can be in many folders, and removing it from a folder never deletes the file.
- **Select several:** <kbd>Ctrl</kbd>+click, <kbd>Shift</kbd>+click, <kbd>Ctrl</kbd>+<kbd>A</kbd>, or press and hold on a phone.
- **🗑️ Delete** (PC only): select, then the small bin at the far right of the selection bar. Files go to the **Recycle Bin**. The confirm button only reacts to a real mouse click, so you can't delete anything by accident.

### 📤 Share a folder with a friend

1. Right-click one of your folders &rarr; **Share folder…**. A small **`.bwlist`** file (a list of the posts, with subfolders) is saved to your Downloads folder.
2. Send it to your friend.
3. In BooruWare they go to **Fetcher &rarr; Shared folder**, load the file and press **Download**.
4. The posts are downloaded into a folder with **the same name**, and put in a Browser folder of that name (subfolders included). Posts they already have are only added to the folder.

Only posts from booru sites can be shared. Your own local files stay private.

---

## Phone and other devices

Browse your library on your phone or tablet, over your **own home Wi-Fi**:

1. On the PC: *Settings &rarr; Phone & devices* &rarr; switch on **Allow phones and other devices** and read the warning.
2. Windows asks for permission once (to let devices on your **private** network connect). Press **Yes**.
3. Scan the **QR code** with your phone, or type the address it shows.
4. Your phone shows a certificate warning the first time. Tap **Advanced &rarr; Continue**, or install BooruWare's certificate once to get rid of it (the steps are in the same settings page).
5. Sign in with your password.

- 📱 Phones can **only browse**: search, view, favorite and sort into folders. **Downloading, deleting, site accounts and settings stay on the PC.**
- The connection is **encrypted (HTTPS)** by default and every device needs the password.
- It only works inside your home network. BooruWare is never reachable from the internet.

### 📱 The Android app (optional)

Instead of the browser you can use the **[BooruWare app for Android](https://github.com/badraccoon404/BooruWare-Android/releases/latest)**. It finds your PC on the Wi-Fi by itself, remembers it (also when its address changes), stays signed in and has no certificate warnings.

1. On the phone, open the [**latest app release**](https://github.com/badraccoon404/BooruWare-Android/releases/latest) (or scan the QR code in *Settings &rarr; Phone & devices* on the PC) and download **`BooruWare-1.0.x.apk`** under *Assets*.
2. Open it and allow installing from your browser when Android asks. Updates install the same way, over the old version.
3. Open the app and tap your PC. The first time it shows a **pairing code**: check that BooruWare on the PC shows the same code in *Settings &rarr; Phone & devices*, then tap **Codes match**.

The app follows the same rules as the browser: phones can only browse.

> [!IMPORTANT]
> Only use phone access on your own private home network, never on public or shared Wi-Fi. Anyone you give your password to can see your library.

<details>
<summary><b>Too much trouble with the certificate warning?</b></summary>

Untick **Encrypt the connection (HTTPS)** in *Settings &rarr; Phone & devices* on the PC and scan the new QR code. Phones then connect with plain `http://`, with no warnings and nothing to install. **But** your password and pictures then travel **unencrypted** over your Wi-Fi. Only do this on your own private home network that you trust.
</details>

<details>
<summary><b>The phone shows nothing or a white page</b></summary>

- Set the PC's Wi-Fi / network to **Private** (*Windows Settings &rarr; Network & internet &rarr; your network*), then switch phone access off and on again.
- Use the address that looks like your router's (usually `192.168.x.x` or `10.0.0.x`), not `172.x.x.x` (WSL / Docker) or a VPN address.
- Same Wi-Fi on both, not a guest network or mobile data.
- A VPN on the PC needs **Allow LAN** / **Local network sharing** switched on.
- Some routers have *AP / client isolation*, which keeps devices apart.
</details>

---

## Encryption

Keep your downloads private: in *Settings &rarr; Privacy & encryption* (on the PC), tick **Enable encryption**.

- 🔒 **New downloads are encrypted** with your BooruWare password as soon as they finish, with scrambled file names. Thumbnails, tag lists, favorites, folders and unticked posts are encrypted too. Folder names stay as they are.
- **Encrypt existing downloads** encrypts what you already have, in the background. **Decrypt all downloads** turns everything back into normal files and switches encryption off.
- Encrypted files **only open in BooruWare**. Inside BooruWare everything works as before, also on phones and in Goon Controller, and videos can still be skipped through.
- With encryption on, BooruWare **asks for your password every time it starts**. **Lock** in the top bar on the PC locks it again for every device.
- 🗝️ **Recovery key:** if you forget your password, it lets you back in (*Forgot your password?* on the sign-in page). Keep it somewhere safe, away from the PC.

> [!WARNING]
> Without your password or your recovery key, encrypted downloads can **never** be opened again, by anyone.

---

## Themes and addons

**🎨 Themes:** press the theme button in the top bar (or *Settings &rarr; Display*) and pick **Dark**, **Light**, **Same as device**, or one of the site themes: **Rule34**, **e621** or **Gelbooru**, each with its own little icon.

**🧩 Addons** add extra features without cluttering the plain program. Switch them on in *Settings &rarr; Addons*. With one addon on, its button sits in the top bar; with several, they're grouped under **&#8943;**.

**🔥 Goon Controller** (included) runs timed sessions with content from a folder, tags, sites or GoonController packs:

- **Session types:** popups all over the screen, a full-screen slideshow, or one chosen video.
- **Modes:** Calm, Normal, Spicy, Intense or Custom, plus a timer.
- **Narrators:** your own audio, start and goodbye sequences, timed clips, text popups.
- **Packs:** use your GoonController packs (popups, wallpapers, sounds, start and goodbye pictures) straight from their folders. Add as many pack folders as you like in *Settings &rarr; Goon Controller*.
- **Panic:** <kbd>Esc</kbd> ends everything at once, always.
- **🌀 Subliminals** (optional): a hypnotic spiral over the session, plus quick text and picture flashes with a click, finger snap or your own sound. Packs go in `data\addons\goon-controller\Subliminals\<pack name>\`.

> [!CAUTION]
> Don't use subliminals if you, or anyone watching, has epilepsy or has ever had a seizure from flashing lights or patterns. Flashes never come faster than 2 per second.

> [!NOTE]
> After every **completed** session (the timer reaches zero and the goodbye has finished), Goon Controller opens my support page on Throne in your browser. It never opens when you end a session early or use panic. You can switch this off in the session window, under *Session*.

**🎬 Get Real** (included) downloads free, public posts from **Redgifs** and **Hypnotube** into your library, with their tags, for your own personal use:

- **Redgifs:** search, a creator, a niche, or **From Reddit / links**. Paste Redgifs links, `u/names` and `r/subreddits` from Reddit, and Get Real finds them on Redgifs, where most Reddit videos are hosted. Reddit itself isn't read. Tag and niche suggestions appear while you type, and posts keep their niches as **Niche** tags you can search in the library (`niche:name`).
- **Hypnotube:** paste video links or list pages (channels, a creator's uploads, search results), or search.
- **Civitai:** search by tag (with suggestions), a creator, or links to pictures, posts and models. The prompt becomes the tags.
- **Pornhub:** search pictures (from albums) or GIFs, or paste albums, GIFs and profiles.
- **EliteBabes** and **PMVHaven:** search, or paste galleries, videos and list pages.
- **Wallhaven:** full-size wallpapers by tags, uploader or links (collections, tags, searches). NSFW needs your free Wallhaven API key.
- **CtrlEm addon:** send a post to someone on CtrlEm as a popup, wallpaper, video overlay or live wallpaper, with your own CtrlEm API key. It sends the post's link on the site it came from (nothing is uploaded), and only reaches people who allow it.
- **Skip tags:** your own blacklist per site (with `*` wildcards). Posts with those tags or words in their title are never downloaded.
- Works with everything else: tags, search, the site filter, encryption and phone browsing. The creator becomes an artist tag.
- Nothing behind a login, paywall or DRM. The safety filter applies, plus tags for real-life content made or shared without consent. Downloading only works on the PC.

**🔲 Censor** (included, optional) covers nipples, penises and vulvas in pictures with **mosaic, blur or black bars**, your choice. BooruWare censors the pictures itself before showing them anywhere: thumbnails, the viewer, previews, Goon Controller and phones.

- A detector made for drawn and anime art ([deepghs anime_censor_detection](https://huggingface.co/deepghs/anime_censor_detection)) checks each picture once on the PC, in the background. What's on screen goes first, and pictures not checked yet can stay blurred until they are.
- Choose what to cover, the sensitivity and an extra margin. Videos and GIFs can be shown or blurred completely.
- Setting it up downloads, once, the AI runtime (about 11 MB) and the detector (about 12 MB, or 45 MB for the more accurate one), shown before anything is downloaded.

**🔒 Paywall** (included, optional) is a self-chosen paywall over your own library, as a little game and a way to support me. Pick **Easy** or **Hard** mode and confirm twice, and every post is blurred until you unlock it with credits. Both modes start with 200 credits; more come from credit packs (100, 200, 500 or 1000 credits) on [Throne](https://throne.com/badraccoon404).

- **Easy:** 5 credits per post, 50 credits to turn it off early, up to $20 per 14 days. **Hard:** 10 credits per post, 100 credits to turn it off early, up to $10 per 14 days.
- **Safeguards:** the spending limit, and turning it off never costs money. Wait 24 hours for free, or spend credits you already have to switch it off at once.
- It only hides posts inside BooruWare. Your files, folders and encryption are never touched.
- **Voice lines (coming soon):** packs in `data\addons\paywall\Voices\<pack name>\`, with files named by when they play: `on`, `off`, `unlock`, `refill`, `empty` (just ran out) and `broke` (tried to unlock without enough credits).

---

## Where your data lives

```
BooruWare\
+-- BooruWare.vbs                 <- start BooruWare the first time (then replaced by BooruWare.exe)
+-- BooruWare.exe                 <- start BooruWare (made on the first start)
+-- BooruWare (debug).bat         <- the same, with a console window for errors
+-- QUICK START.txt  READ ME.txt  <- the guides
+-- engine\  web\  addons\        <- the program itself (replaced by updates)
+-- Downloads\                    <- downloads, if you didn't choose your own folder
|   +-- Artist A\                 <- a collection folder made with "+ New"
|       +-- rule34_19536559.png   <- site_postnumber.extension
|       +-- image tags\           <- every file's site, rating, link and all tags
+-- data\                         <- YOUR data - never touched by updates
    +-- library.json              <- favorites and folders
    +-- settings.json             <- library folders and settings
    +-- fetch.json                <- download options and blacklists
    +-- accounts.json             <- site accounts (API keys encrypted)
    +-- fetch-skips.json          <- the posts you unticked in Preview
    +-- auth.json                 <- your password (stored scrambled, never as plain text)
    +-- vault.json                <- the encryption key, locked with your password and recovery key
    +-- thumbs\  cache\           <- thumbnails (made automatically, safe to delete)
    +-- webview2\                 <- the window parts from Microsoft
    +-- addons\                   <- addon settings and your narrator files
    +-- log.txt                   <- what happened (useful when something goes wrong)
```

- **💾 Back up** everything by copying the `data` folder.
- **Duplicates** are skipped: a post you already have in a folder is never downloaded twice.
- **Forgot your password?** On the sign-in page, choose **Forgot your password?** and enter your **recovery key**. You set a new password and keep everything. BooruWare shows the recovery key once after your first sign-in, and you can see it again in *Settings &rarr; Privacy & encryption*.

---

## Updating

BooruWare checks for updates by itself. The button at the bottom of the sidebar shows **Up to date**, or **Update to vX.X** when a new version is out. Click it and BooruWare downloads the update, replaces its program files and restarts.

**Your favorites, folders, settings, accounts, password and narrators are always kept.**

You can also update by hand: download the newest zip from [Releases](https://github.com/badraccoon404/BooruWare/releases) and extract it over your old folder (keep the `data` folder).

---

## Troubleshooting

The **?** button in BooruWare has a full troubleshooting guide. The most common problems:

| Problem | Fix |
|---|---|
| **Nothing opens** | Look for the icon in the tray (behind the **^** arrow by the clock). Otherwise start `BooruWare (debug).bat` to see the error, and check `data\log.txt`. |
| **The first start takes long** | It downloads the window parts from Microsoft once. Give it up to a minute. |
| **"Could not start: no port could be opened"** | Some VPNs, WSL, Docker or Hyper-V reserve network ports. BooruWare already tries many ports by itself, so restart the PC and try again. |
| **Test says "Access denied (HTTP 401 / 403)"** | Danbooru / e621 need your *username* (not e-mail). Gelbooru / Rule34 need your numeric *user ID* (not username). Copy the key without spaces. |
| **"The site says we are going too fast (HTTP 429)"** | Lower **Files at once** or raise **Wait between downloads** in **Options**. |
| **Rule34 / Gelbooru favorites don't work** | Use the browser helper. See [Favorites](#favorites). |
| **New downloads don't show up** | Press **New downloads found &middot; Refresh** at the bottom of the sidebar, or **Rescan library** in *Settings &rarr; Library*. |
| **The library is empty** | *Settings &rarr; Library* marks a moved or renamed folder with **&#9888; folder not found**. Remove it, add the new location and press **Save folders**. |
| **The phone can't connect / shows a white page** | See [The phone shows nothing or a white page](#phone-and-other-devices). |
| **A video doesn't play** | MP4, WebM and most MOV files play. MKV / AVI / WMV usually don't, so use *Show file in Explorer*. |
| **Some video thumbnails stay empty** | Put `ffmpeg.exe` (from [ffmpeg.org](https://ffmpeg.org)) in the BooruWare folder and restart. |
| **A site doesn't work in my country** | BooruWare connects like your browser does. If a site blocks your country or asks for age verification, it's blocked here too, and BooruWare doesn't get around that. |

Still stuck? [Open an issue](https://github.com/badraccoon404/BooruWare/issues) and include the last lines of `data\log.txt`. **Remove folder names, usernames and anything else you'd rather keep private first.**

---

## Privacy and safety

- **No tracking, no ads, no accounts with me.** BooruWare only connects to the sites you choose, to GitHub to check for updates, and once to Microsoft for its window parts.
- **Everything stays on your PC:** your files, favorites, folders, settings, accounts and logs.
- **🔒 Encrypted API keys,** locked to your Windows account and never shown to the page or phones.
- **🔒 Optional encryption** of all your downloads with your password (AES-256), with a recovery key.
- **🔑 Password protected,** also on the PC itself. The password is stored scrambled (PBKDF2), and too many wrong tries lock that device out for a while.
- **📱 Phone access is off by default.** When you switch it on, it only works on your private home network, with your password, and phones can only browse.
- **🛡️ Safety filter:** content involving minors is always blocked on every site, in searches, suggestions, previews and downloads. It can't be turned off.
- **Your files are safe.** BooruWare never changes your old programs' files, and deleting only ever moves files to the Recycle Bin, from the PC itself.
- **Respectful downloading:** BooruWare spaces out its requests, backs off when a site asks it to, and identifies itself honestly.
- **Open and readable:** all of BooruWare is plain code you can read in Notepad.

---

## Support the project

BooruWare is **completely free**. I make these programs in my free time, and they take quite some effort. If you enjoy BooruWare and want to see more programs and future updates, any support is very welcome and truly appreciated.

<p align="center">
  <a href="https://throne.com/badraccoon404"><img src="https://img.shields.io/badge/%E2%99%A5%20Support%20me%20on-Throne-ff5f8f?style=for-the-badge" alt="Support me on Throne"></a>
</p>

You can also find the **♥ Support** button in the top-right corner of BooruWare.

---

## Disclaimer

BooruWare is a free tool that downloads files other people have posted on public websites and shows files that are on your own computer. Badraccoon404, the maker of BooruWare, does not host, own, upload, control or review any of that content, and is not responsible for what users search for, download, keep, view or share. **You alone are responsible** for how you use BooruWare, for the content you download and view with it, and for following the laws of your country and the terms of service of the websites you use.

BooruWare is meant for **adults (18+) only**. By using it you confirm that you are a legal adult and that viewing adult content is legal where you live.

BooruWare is provided **"as is", without any warranty** of any kind. To the extent the law allows, Badraccoon404 is not liable for any damage, data loss, account restriction or legal consequence resulting from its use.

BooruWare is not affiliated with, endorsed by or connected to any of the websites it supports. All names and trademarks belong to their owners.

---

## License

Copyright &copy; 2026 Badraccoon404. BooruWare is free to download and use. See [LICENSE](LICENSE.txt) for the details.

<p align="center">Made with ♥ by <b>Badraccoon404</b> &bull; Happy fetching and browsing!</p>
