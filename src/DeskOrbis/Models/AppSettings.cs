using System.Collections.Generic;
using DeskOrbis.Localization;

namespace DeskOrbis.Models;

/// <summary>settings.json のルート。</summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>表示する言語のコード（ja・en など）。auto = インストールで選んだ言語 → Windows の表示言語。変えたら再起動で反映。</summary>
    public string Language { get; set; } = "auto";

    /// <summary>例: "Alt+Space", "Alt+Q", "Pause"</summary>
    public string Hotkey { get; set; } = "Alt+Space";

    /// <summary>展開アニメーションの有無。</summary>
    public bool Animation { get; set; } = true;

    /// <summary>カテゴリにマウスを乗せると第2リングを展開する。</summary>
    public bool HoverExpand { get; set; } = true;

    /// <summary>マウスを乗せてから展開するまでの時間(ms)。通過しただけで切り替わるのを防ぐ。0で即時。</summary>
    public int HoverDelayMs { get; set; } = 100;

    /// <summary>起動した項目を履歴に記録し、検索欄の初期表示に出す。</summary>
    public bool HistoryEnabled { get; set; } = true;

    /// <summary>
    /// 検索欄に「最近使った項目」を表示する。オフでも記録は続ける（人に画面を見られる場面向け）。
    /// </summary>
    public bool ShowRecent { get; set; } = true;

    /// <summary>検索で、スタートメニューの「すべてのアプリ」（登録していないアプリ）も探す。</summary>
    public bool SearchStartMenuApps { get; set; } = true;

    /// <summary>フォルダの項目にマウスを乗せる（または進む）と、中身をリングに並べる（新しい順に上限件数まで）。</summary>
    public bool BrowseFolders { get; set; } = true;

    /// <summary>起動中のアプリに印を付け、クリックで新しく起動せずにそのウィンドウへ切り替える。</summary>
    public bool SwitchToRunning { get; set; } = true;

    /// <summary>ホーム（カテゴリを選ぶ前）に、よく使う項目を外側のリングに並べる（履歴の記録がオンのとき）。</summary>
    public bool ShowFrequentOnHome { get; set; } = true;

    /// <summary>リングの横に、今のリングの項目を縦の一覧で表示する（行を押しても選べる）。</summary>
    public bool ShowListPanel { get; set; } = true;

    /// <summary>キー操作のヒント（どの矢印・キーで何が起きるか）を、一覧の下に表示する。</summary>
    public bool ShowKeyHints { get; set; } = true;

    /// <summary>円（背景）の色 "#RRGGBB"。</summary>
    public string DiscColor { get; set; } = AppearancePresets.DefaultDiscColor;

    /// <summary>配色（ダーク／ライト／Windows の設定に合わせる）。</summary>
    public ColorTheme Theme { get; set; } = ColorTheme.Dark;

    /// <summary>ライト配色のときの円（背景）の色（#RRGGBB）。ダーク配色のときは DiscColor。</summary>
    public string DiscColorLight { get; set; } = AppearancePresets.DefaultLightDiscColor;

    /// <summary>円（背景）の不透明度（50〜100%）。</summary>
    public int DiscOpacity { get; set; } = 95;

    /// <summary>星のきらめき（円を宇宙に見立てた演出）。</summary>
    public bool StarEffect { get; set; } = true;

    /// <summary>メニューの大きさ（%）。80〜130。</summary>
    public int MenuScale { get; set; } = 100;

    /// <summary>新しいバージョンを自動で確認する（1日1回、GitHub に最新版の番号を問い合わせる）。</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>操作音（メニューを開く・起動する）。</summary>
    public bool Sounds { get; set; }

    /// <summary>操作音の種類。</summary>
    public SoundTheme SoundTheme { get; set; } = SoundTheme.Nebula;

    /// <summary>操作音の音量（%）。10〜100。</summary>
    public int SoundVolume { get; set; } = 60;

    /// <summary>操作音を鳴らす場面: メニューを開くとき。</summary>
    public bool SoundOnOpen { get; set; } = true;

    /// <summary>操作音を鳴らす場面: リングを回すとき（ホイール・方向キー）。</summary>
    public bool SoundOnRotate { get; set; } = true;

    /// <summary>操作音を鳴らす場面: 項目を起動するとき。</summary>
    public bool SoundOnLaunch { get; set; } = true;

    /// <summary>
    /// 初回の案内を表示済みか。初めての起動（初期設定を作ったとき）だけ false にして案内を出す。
    /// 以前の設定ファイルにはこの項目が無いので、既定は true（更新した人には出さない）。
    /// </summary>
    public bool GuideShown { get; set; } = true;

    /// <summary>項目を起動するときの演出。</summary>
    public LaunchEffect LaunchEffect { get; set; } = LaunchEffect.ShootingStar;

    /// <summary>
    /// 第1リングのカテゴリ。Slot 0〜7（0=12時、時計回りに45°ずつ）。
    /// Slot が無効・重複の場合は 上→右→下→左→斜め の順で空きに配置する。
    /// </summary>
    public List<Category> Categories { get; set; } = new();

    public List<LaunchItem> Items { get; set; } = new();

    /// <summary>使っている項目セットの名前（仕事用・自宅用など）。中身は Categories / Items。</summary>
    public string ActiveItemSet { get; set; } = L.T("メイン");

    /// <summary>使っている項目セットの、一覧での位置（ほかのセットの並びに差し込む位置）。</summary>
    public int ActiveItemSetIndex { get; set; }

    /// <summary>ほかの項目セット（切り替えると、使っているセットと中身を入れ替える）。</summary>
    public List<ItemSet> OtherItemSets { get; set; } = new();
}

/// <summary>項目セット: リングに並べるカテゴリと項目の組（仕事用・自宅用など）。見た目や動作の設定は全セット共通。</summary>
public sealed class ItemSet
{
    public string Name { get; set; } = "";
    public List<Category> Categories { get; set; } = new();
    public List<LaunchItem> Items { get; set; } = new();
}

/// <summary>項目を起動するときの演出。</summary>
public enum LaunchEffect
{
    None,
    /// <summary>輝く: 光の輪と十字の輝き。</summary>
    Shine,
    /// <summary>超新星: 閃光・衝撃波・星くずが飛び散る。</summary>
    Supernova,
    /// <summary>流れ星: 光の尾を引いて外側へ飛んでいく。</summary>
    ShootingStar,
    /// <summary>上の3つから毎回ランダム。</summary>
    Random,
}

/// <summary>配色。</summary>
public enum ColorTheme
{
    Dark,
    Light,
    /// <summary>Windows の「アプリ モード」（ライト／ダーク）に合わせる。</summary>
    System,
}

/// <summary>操作音の種類（どれも宇宙・神秘的な雰囲気の音を、その場で波形から作る）。</summary>
public enum SoundTheme
{
    /// <summary>星くず: きらめく高い鈴の音。</summary>
    Stardust,
    /// <summary>宇宙の鐘: 余韻の長い、うなりのある鐘。</summary>
    CosmicBell,
    /// <summary>星雲: ふわっと広がる和音。</summary>
    Nebula,
    /// <summary>流れ星: 左右に流れる音と、光の粒。</summary>
    ShootingStar,
    /// <summary>深宇宙: 遠くで響く、探査機の信号のような音。</summary>
    DeepSpace,
    /// <summary>水晶: 澄んだガラスの音。</summary>
    Crystal,
}

public sealed class Category
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Segoe Fluent Icons のグリフ文字。</summary>
    public string Glyph { get; set; } = "";

    /// <summary>0〜7。0=12時、1=1時半 … 7=10時半。</summary>
    public int Slot { get; set; }

    /// <summary>"#RRGGBB" 形式。指定時は枠線色に使う（null は既定の色）。</summary>
    public string? Color { get; set; }
}

public enum ItemType
{
    App,
    File,
    Folder,
    Url,

    /// <summary>グループ（カテゴリの中のフォルダ）。中身は ParentId でこのグループを指す項目。</summary>
    Group,

    /// <summary>リンク（別の場所にある項目への参照）。LinkTargetId の項目として起動する。</summary>
    Link,

    /// <summary>定型文。Target の文章を、メニューを開く前のアプリに貼り付ける（またはコピーする）。</summary>
    Text,

    /// <summary>コマンド。Target のコマンドの文をコマンドプロンプト（cmd.exe）で実行する。</summary>
    Command,
}

public sealed class LaunchItem
{
    public string Id { get; set; } = "";

    /// <summary>所属カテゴリ（グループの中の項目も、そのグループが属するカテゴリ）。</summary>
    public string CategoryId { get; set; } = "";

    /// <summary>所属グループの Id。null ならカテゴリの直下。</summary>
    public string? ParentId { get; set; }

    public string Name { get; set; } = "";
    public ItemType Type { get; set; }

    /// <summary>パスまたはURL。環境変数（%USERPROFILE% など）を展開する。グループ・リンクでは使わない。</summary>
    public string Target { get; set; } = "";

    /// <summary>リンクの参照先の項目 Id（Type = Link のとき）。</summary>
    public string? LinkTargetId { get; set; }

    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }

    /// <summary>グループのアイコン（Segoe Fluent Icons のグリフ文字）。</summary>
    public string? Icon { get; set; }

    /// <summary>"#RRGGBB" 形式。指定時は枠線色に使う。</summary>
    public string? Color { get; set; }

    public int Order { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>管理者として実行する（アプリ・コマンド）。起動のたびに Windows の確認が出る。</summary>
    public bool RunAsAdmin { get; set; }

    /// <summary>コマンド: 実行後もウィンドウを開いたままにする（結果を確認したいとき）。</summary>
    public bool KeepWindowOpen { get; set; }

    /// <summary>起動用の複製（右クリックの「管理者として実行」など、その場だけ設定を変えて起動するとき）。</summary>
    public LaunchItem CopyForLaunch() => (LaunchItem)MemberwiseClone();
}
