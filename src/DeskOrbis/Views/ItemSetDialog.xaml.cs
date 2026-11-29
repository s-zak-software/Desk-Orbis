using System;
using System.Windows;
using DeskOrbis.Services;

namespace DeskOrbis.Views;

/// <summary>項目セットの作成（名前と中身の作り方）・名前の変更。</summary>
public partial class ItemSetDialog : Window
{
    private readonly Func<string, string?> _validate;

    public string SetName => NameBox.Text.Trim();

    public NewItemSetContent NewContent =>
        CopyCategoriesRadio.IsChecked == true ? NewItemSetContent.CopyCategories
        : EmptyRadio.IsChecked == true ? NewItemSetContent.Empty
        : NewItemSetContent.CopyAll;

    /// <param name="create">true: 新しく作る（中身の作り方も選ぶ）／false: 名前の変更。</param>
    /// <param name="validate">名前を確かめる。使えないときは理由を返す。</param>
    public ItemSetDialog(bool create, string currentName, string initialName, Func<string, string?> validate)
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        _validate = validate;
        Title = create ? "新しい項目セット" : "項目セットの名前を変更";
        PromptText.Text = create
            ? $"新しい項目セットの名前を入力してください（例: 仕事用・自宅用）。作ると、そのセットに切り替わります。\n今のセット: {currentName}"
            : $"「{currentName}」の新しい名前を入力してください。";
        ContentPanel.Visibility = create ? Visibility.Visible : Visibility.Collapsed;
        NameBox.Text = initialName;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
            Activate();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var error = _validate(SetName);
        if (error != null)
        {
            ErrorText.Text = error;
            NameBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
