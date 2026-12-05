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
| `add_text` | テキストアイテムを追加 |
| `update_text` | テキストアイテムの本文を変更 |
| `delete_text` | テキストアイテムを削除 |

フレームとレイヤーは 0 始まりです。追加時、指定レイヤーが埋まっていると YMM4 が別のレイヤーを選択することがあります。編集は YMM4 の「元に戻す」で取り消せます。アイテム ID は実行中の YMM4 内だけで有効です。音声生成とプロジェクトの保存は YMM4 の画面で行ってください。

## ビルド

[4.58.0.0 の更新履歴](https://manjubox.net/ymm4/release/4.58.0.0/) で .NET 11 への移行を確認し、4.57 で追加された型付きコマンドを利用しています。[公式サンプル](https://github.com/manju-summoner/YukkuriMovieMaker4PluginSamples) と [YMM4TaskManagerPlugin](https://github.com/taisan11/YMM4TaskManagerPlugin) のプラグイン構成を参考にしています。

.NET 11 SDK をインストールし、以下を PowerShell で実行します。成果物は `publish/` に出力されます。

```powershell
$env:YMM4_PATH = 'C:\path\to\YukkuriMovieMaker4'
dotnet publish src/YMM4MCP -c Release
```

テスト用 YMM4 にも配置する場合は、YMM4 を終了してから `-p:DeployToYmm4=true` を付けます。ASP.NET Core と MCP の依存ライブラリはプラグイン専用のロードコンテキストから読み込みます。YMM4 への .NET ランタイムの追加インストールは不要です。

起動後の動作確認には `tests/Smoke-Mcp.ps1` を使えます。テストは使い捨てのプロジェクトで実行してください。
