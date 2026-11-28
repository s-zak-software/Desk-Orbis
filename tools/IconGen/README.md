# IconGen

Desk-Orbis のアイコンを生成するツール。WPF のベクター描画で各サイズを描き、`.ico` に書き出す。

```
dotnet run --project tools/IconGen -- src/DeskOrbis/Assets [プレビューPNGのパス]
```

- `DeskOrbis.ico` … 角丸タイル付き、16〜256px。exe・ウィンドウ・通知領域・通知（ポップアップ）で共通に使う

デザインや色を変えるときは `Program.cs` の `Draw` を編集して再生成する。
