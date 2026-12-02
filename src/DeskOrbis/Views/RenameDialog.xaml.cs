using System;
using System.IO;
using System.Windows;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// 名前の変更（メニューで F2、または右クリックの「名前の変更」）。
/// 登録した項目・グループ・カテゴリの名前、フォルダの中身（実際のファイル・フォルダ）の名前を変える。
/// 登録したファイル・フォルダの項目では、実際のファイル（フォルダ）の名前も一緒に変えられる。
/// </summary>
public partial class RenameDialog : Window
{
    private readonly Func<string, bool, string?> _validate;

    public string NewName => NameBox.Text.Trim();

    /// <summary>実際のファイル（フォルダ）の名前も変えるか。</summary>
    public bool RenameFile => FileCheck.Visibility == Visibility.Visible && FileCheck.IsChecked == true;

    /// <param name="prompt">説明の文。</param>
    /// <param name="initialName">今の名前。</param>
    /// <param name="selectBaseName">ファイル名として扱い、拡張子の前までを選んだ状態にする（エクスプローラーと同じ）。</param>
    /// <param name="fileOption">登録したファイル・フォルダの項目なら、「実際の名前も変える」の文言（それ以外は null）。</param>
    /// <param name="validate">(新しい名前, 実際の名前も変えるか) を確かめる。使えないときは理由を返す。</param>
    public RenameDialog(string prompt, string initialName, bool selectBaseName, string? fileOption, string? fileNote, Func<string, bool, string?> validate)
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        _validate = validate;
        PromptText.Text = prompt;
        NameBox.Text = initialName;
        if (fileOption != null)
        {
            FileCheck.Content = fileOption;
            FileCheck.Visibility = Visibility.Visible;
            FileNote.Text = fileNote ?? "";
            FileNote.Visibility = string.IsNullOrEmpty(fileNote) ? Visibility.Collapsed : Visibility.Visible;
        }
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            int ext = selectBaseName ? Path.GetExtension(initialName).Length : 0;
            if (ext > 0 && ext < initialName.Length) NameBox.Select(0, initialName.Length - ext);
            else NameBox.SelectAll();
            Activate();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var error = NewName.Length == 0 ? L.T("名前を入力してください。") : _validate(NewName, RenameFile);
        if (error != null)
        {
            ErrorText.Text = error;
            NameBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
