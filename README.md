# Desk-Orbis

[日本語](#日本語) | [English](#english)

## 日本語

ホットキー（Alt + Space）で呼び出す、円形のデスクトップランチャーです。
アプリ・ファイル・フォルダ・URL を、中心から広がる2つのリングにまとめて素早く起動できます。

<p align="center"><img src="images/main_ja.png" width="720" alt="Desk-Orbis のメニュー。中央から8方向にカテゴリが並び、選んだ「仕事」の項目（Outlook・Word・Excel など）が外側のリングに並び、右には同じ項目が縦の一覧でも並んでいる"></p>

| ホーム（よく使う項目） | グループの中 |
|:---:|:---:|
| <img src="images/home_ja.png" width="400" alt="ホーム。内側にカテゴリ、外側によく使う項目が並ぶ"> | <img src="images/group_ja.png" width="400" alt="「日常業務」グループの中。内側に今の階層、外側にグループの中身が並ぶ"> |
| **文字を打つだけで検索** | **ライトの配色** |
| <img src="images/search_ja.png" width="291" alt="「ex」と打って検索した結果の一覧"> | <img src="images/light_ja.png" width="400" alt="ライトの配色のメニュー"> |

### ダウンロード

[Releases](https://github.com/s-zak-software/Desk-Orbis/releases/latest) から `Desk-Orbis-<バージョン>-setup.exe` をダウンロードして実行してください。

- 動作環境: Windows 10 / 11（64bit）。ほかに必要なソフトはありません。
- 管理者権限は不要です（`%LOCALAPPDATA%\Programs\Desk-Orbis` にインストールされます）。
- 「Windows によって PC が保護されました」と表示された場合は、「詳細情報」→「実行」を選んでください（署名のない個人開発のソフトのため表示されます）。
- ダウンロードしたファイルは、リリースに添付した `SHA256SUMS.txt` の値と照合できます（PowerShell: `Get-FileHash .\Desk-Orbis-<バージョン>-setup.exe`）。

### 主な機能

- 8方向のカテゴリと外側のリングで、マウスでもキーボード（矢印キー）でも素早く選んで起動
- Ctrl+数字（テンキーの並び）で、見えている8つの位置の項目をひと押しで選ぶ
- リングの横に、今のリングの項目を縦の一覧でも表示（長い名前も全文で読める。キー操作のヒント付き）
- メニューを開いて文字を打つだけで検索（日本語入力のまま・スタートメニューのアプリも対象）
- 最近使った項目、グループ（3段まで）、リンク、フォルダの中身をリングでたどる
- 項目セット（仕事用・自宅用など）の切り替え
- ダーク／ライトの配色、起動の演出、宇宙をイメージした6種類の操作音
- 10言語に対応（日本語・英語・中国語（簡体字・繁体字）・韓国語・ドイツ語・フランス語・スペイン語・ポルトガル語（ブラジル）・ベトナム語）
- 設定の自動バックアップ、書き出し・読み込み

詳しい使い方は [build/README.txt](build/README.txt) を参照してください（インストール先にも同じものが入ります）。

### プライバシー

Desk-Orbis は、1日1回 GitHub に最新版の番号を問い合わせる（つながらなかったときは時間をおいて問い合わせ直す）以外に通信しません（設定でオフにできます）。
使い方などの情報は送りません。起動履歴は PC の中（`%APPDATA%\Desk-Orbis`）にだけ保存します。

### 開発の応援

Desk-Orbis は無料でお使いいただけます。開発を応援していただけると励みになります。通知領域のアイコンを右クリック →「開発を応援する...」（または設定画面の左下）から開けます。
応援しなくても、すべての機能をお使いいただけます（応援による機能の追加やお礼の品はありません）。

- 日本から: [OFUSE](https://ofuse.me/c3ac3f49)
- 海外から: [Ko-fi](https://ko-fi.com/szaksoftware)

### ライセンス

Copyright (c) 2026 s.zak.software. All rights reserved.

配布する実行ファイル・インストーラーは無償で使用できます。ソースコードは参照のために公開しているもので、
オープンソースのライセンスではありません。改変・再配布・派生物の作成はできません。詳しくは [LICENSE.txt](LICENSE.txt) を参照してください。

---

## English

A circular desktop launcher that opens with a hotkey (Alt + Space).
Launch apps, files, folders and URLs quickly from two rings that spread out from the center.

<p align="center"><img src="images/main_en.png" width="720" alt="The Desk-Orbis menu. Categories in 8 directions around the center; the items of the selected Work category (Outlook, Word, Excel, ...) on the outer ring, and the same items in a vertical list on the right"></p>

| Home (frequently used items) | Inside a group |
|:---:|:---:|
| <img src="images/home_en.png" width="400" alt="Home: categories on the inner ring and frequently used items on the outer ring"> | <img src="images/group_en.png" width="400" alt="Inside the Daily tasks group: the current level on the inner ring and the group's contents outside"> |
| **Search by just typing** | **Light theme** |
| <img src="images/search_en.png" width="291" alt="Search results after typing ex"> | <img src="images/light_en.png" width="400" alt="The menu in the light theme"> |

### Download

Download `Desk-Orbis-<version>-setup.exe` from [Releases](https://github.com/s-zak-software/Desk-Orbis/releases/latest) and run it.

- Requirements: Windows 10 / 11 (64-bit). No other software is required.
- Administrator rights are not required (installed in `%LOCALAPPDATA%\Programs\Desk-Orbis`).
- If "Windows protected your PC" appears, choose "More info" → "Run anyway" (it appears because this is an unsigned app by an individual developer).
- You can verify the download against `SHA256SUMS.txt` attached to the release (PowerShell: `Get-FileHash .\Desk-Orbis-<version>-setup.exe`).

### Features

- Pick and launch quickly with the mouse or the keyboard (arrow keys), using 8 category directions and an outer ring
- Pick any of the 8 visible positions in one keystroke with Ctrl+number, laid out like the numeric keypad
- A vertical list of the current ring beside it (long names shown in full, with keyboard hints)
- Search by just typing after opening the menu (Start menu apps are included)
- Recently used items, groups (up to 3 levels), links, and browsing folder contents on the ring
- Item sets (for work, for home, ...) you can switch between
- Dark / light themes, launch effects, and 6 space-themed sound styles
- 10 languages (Japanese, English, Simplified Chinese, Traditional Chinese, Korean, German, French, Spanish, Portuguese (Brazil), Vietnamese)
- Automatic settings backups, export and import

See [build/README.en.txt](build/README.en.txt) for details (the same file is installed with the app).

### Privacy

Apart from asking GitHub for the latest version number once a day (retrying later if it cannot connect; you can turn this off), Desk-Orbis does not connect to the internet.
No usage information is sent. Launch history is stored only on your PC (`%APPDATA%\Desk-Orbis`).

### Supporting development

Desk-Orbis is free to use. Your support for its development is a great encouragement. Right-click the notification area icon → "Support development..." (or the button at the bottom left of Settings).
All features are available whether or not you support it (supporting does not unlock features or come with rewards).

- From Japan: [OFUSE](https://ofuse.me/c3ac3f49)
- From outside Japan: [Ko-fi](https://ko-fi.com/szaksoftware)

### License

Copyright (c) 2026 s.zak.software. All rights reserved.

The distributed executable and installer are free to use. The source code is published for reference only and is not
under an open source license; modification, redistribution and derivative works are not permitted. See [LICENSE.txt](LICENSE.txt).
