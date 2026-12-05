# YMM4 MCP

ゆっくりMovieMaker4 / Lite の編集中のプロジェクトを、ローカルの MCP クライアントから操作するプラグインです。公式の [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) と Streamable HTTP を使用します。

## 導入・接続

1. YMM4 **4.58.0.0 以降**（Windows x64）で `YMM4MCP.v.*.ymme` を開き、必要なら YMM4 を再起動します。
2. ツールメニューの **YMM4 MCP** を開き、ポート（初期値 `58740`）を指定して **開始** を押します。
3. 表示された URL と **Bearer トークンをコピー** で取得したトークンを、Streamable HTTP とカスタムヘッダーに対応するクライアントに設定します。たとえば VS Code の `.vscode/mcp.json`:

```json
{
  "servers": {
    "ymm4": {
      "type": "http",
      "url": "http://127.0.0.1:58740/mcp",
      "headers": {
        "Authorization": "Bearer ${input:ymm4-mcp-token}"
      }
    }
  },
  "inputs": [
    {
      "type": "promptString",
      "id": "ymm4-mcp-token",
      "description": "YMM4 MCP の現在のトークン",
      "password": true
    }
  ]
}
```

サーバーは手動で開始したときだけ IPv4 ループバックで待ち受けます。再起動のたびにトークンが変わります。トークンを共有・コミットせず、接続先のクライアントだけに渡してください。ブラウザ由来の Origin 付きリクエストは受け付けません。使い終わったら **停止** を押してください。

## ツール

| 名前 | 操作 |
| --- | --- |
| `get_project` | YMM4 バージョン、アクティブシーン、解像度、FPS、再生位置を取得 |
| `list_scenes` | プロジェクト内のシーンを一覧表示 |
| `list_items` | 指定したシーンのアイテムをページ分割して表示 |
| `seek` | アクティブシーンの指定フレームに移動 |
| `list_item_types` / `get_item_template` | 生成可能なアイテムの型一覧（読み込み済みプラグインを含む）と、追加用のひな形 JSON を取得 |
| `list_effect_types` / `get_effect_template` | 登録済みの映像・音声エフェクトの `$type`、表示名、カテゴリ、ひな形 JSON を取得 |
| `describe_type` | アイテム・エフェクトや一部のパラメーター型について、JSON のフィールド、.NET 型、アニメーション対応、表示名・説明、スライダー範囲や列挙値を取得 |
| `get_item` | `.ymmp` の `Timelines[].Items[]` と同じ形式で、アイテム 1 個の JSON を取得 |
| `add_item` / `update_item` / `delete_item` | アイテムの種類を問わず、JSON で追加・更新・移動・削除 |
| `get_preview_screenshot` | 現在のプレビューを、UI や選択枠のない MCP の `image/png` として取得 (`alpha: true` で透過を保持) |

### アイテム JSON とプレビュー

1. `list_items` で ID を調べ、`get_item` に `{"itemId":"…"}` を渡すと `item` に `$type` とプロパティが返ります。別のシーンを操作する場合は `sceneId` も指定します。
2. `update_item` に `{"itemId":"…","patch":{"Frame":120,"Remark":"移動済み"}}` を渡すと、指定のプロパティだけを更新します。ネストしたオブジェクトはマージされ、配列は全体が置き換わります。アイテム自体の型や ID は変わりません。
3. `get_item_template` に `{"type":"ShapeItem"}` を渡すか、既存の `item` をコピーし、`Frame`、`Layer`、`Length` などを設定して `add_item` の `item` 引数に渡します。型を指定する `$type` は省略できません。既存のグループに誤って参加しないよう、追加時は `Group` が `0` になります。JSON の追加・更新は空いているフレーム範囲とレイヤーを指定してください。
4. 再生を止めて `seek` し、`get_preview_screenshot` を呼び出すと指定位置の画像を取得できます。画像はプロジェクト解像度（最大 8,294,400 ピクセル）で返ります。

JSON の入力は現在の YMM4 で使用できる型に限定されます。素材やキャラクターを参照するアイテムには、YMM4 からアクセスできるファイルや設定済みのキャラクターが必要です。別プロジェクトの `.ymmp` からコピーする場合は素材パスやシーン参照を移植先に合わせてください。リクエストの上限は 1 MiB です。

テキストも共通ツールで編集します。たとえば `get_item_template` で `TextItem` を取得するか、`update_item` に `{"itemId":"…","patch":{"Text":"新しい本文"}}` を渡します。

エフェクトを追加するには `list_effect_types`（`kind: "video"` または `"audio"` で絞り込み可能）で `$type` を調べ、`get_effect_template` の `type` 引数へ渡します。返された `effect` を、対象に応じて `update_item` の `patch.VideoEffects` または `patch.AudioEffects` に含めます。配列は全体が置き換わるので、既存の効果を残す場合は `get_item` から取得した配列に新しい効果を足してください。設定項目は `describe_type` に同じ `type` を渡して確認できます。`sliderMin` / `sliderMax` は UI の既定範囲で、パラメーターの絶対的な制約ではありません。

フレームとレイヤーは 0 始まりです。編集は YMM4 の「元に戻す」で取り消せます。アイテム ID は実行中の YMM4 内だけで有効です。音声生成とプロジェクトの保存は YMM4 の画面で行ってください。

## ビルド

[4.58.0.0 の更新履歴](https://manjubox.net/ymm4/release/4.58.0.0/) で .NET 11 への移行を確認し、4.57 で追加された型付きコマンドを利用しています。[公式サンプル](https://github.com/manju-summoner/YukkuriMovieMaker4PluginSamples) と [YMM4TaskManagerPlugin](https://github.com/taisan11/YMM4TaskManagerPlugin) のプラグイン構成を参考にしています。

.NET 11 SDK をインストールし、以下を PowerShell で実行します。成果物は `publish/` に出力されます。

```powershell
$env:YMM4_PATH = 'C:\path\to\YukkuriMovieMaker4'
dotnet publish src/YMM4MCP -c Release
```

テスト用 YMM4 にも配置する場合は、YMM4 を終了してから `-p:DeployToYmm4=true` を付けます。ASP.NET Core と MCP の依存ライブラリはプラグイン専用のロードコンテキストから読み込みます。YMM4 への .NET ランタイムの追加インストールは不要です。

起動後の動作確認には `tests/Smoke-Mcp.ps1` を使えます。テストは使い捨てのプロジェクトで実行してください。
