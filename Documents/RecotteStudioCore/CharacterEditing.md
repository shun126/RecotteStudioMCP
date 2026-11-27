# 立ち絵の表示時間・位置・サイズ

## カットと視点の操作

| operations の type | 引数と結果 |
| --- | --- |
| splitTimelineObject | target と time（タイムライン上の秒）。元キーは前半に残り、後半には結果の createdObjectId が付く。 |
| duplicateTimelineObject | target と start、end（絶対秒）。同じレイヤーの空き区間に立ち絵だけを複製する。 |
| setCharacterCamera | target と position、lookAt の一方または両方。各値はモデル座標の [x,y,z]。既存の camera を一覧で読み、position を変えると視点が変わる。両点を同じ量ずらすと構図を平行移動できる。 |
| resetCharacterCamera | target の視点と注視点を、その話者レイヤーに保存された初期値に戻す。 |

一覧の canSplit、canDuplicate、canSetCamera、canResetCamera を確認する。分割結果のキーはプレビューで取得し、同じ入力に対するバッチの次の操作に指定できる。カメラはモデル定義から3Dと判定できる立ち絵に対応し、表示矩形・画角・クリッピング面は保持する。エフェクト・キー・スナップ依存を持つクリップの分割・複製、立ち絵同士が重なる新規区間は拒否する。

boundsKeyframes は保存された配列の読み取り用コピー。017にはキーがなく、秒への変換・編集・補間方式の指定は未対応。画面サイズ変更は既存どおりキー付き矩形を警告付きで保持する。importCharacter の取り込み元は立ち絵が1本のテンプレートを使い、取り込み後に分割する。

たとえば016の先頭5秒を、開始から2秒の引きと残り3秒のアップに分けるには、まず次の1操作をプレビューする。

```json
[{ "type": "splitTimelineObject", "target": { "layerIndex": 1, "objectKey": 1000 }, "time": 2 }]
```

プレビューで後半のキーが1003なら、同じ入力に次の2操作をまとめて適用して別名保存する。

```json
[
  { "type": "splitTimelineObject", "target": { "layerIndex": 1, "objectKey": 1000 }, "time": 2 },
  { "type": "setObjectBounds", "target": { "layerIndex": 1, "objectKey": 1003 }, "x": 397, "y": 43, "width": 1125, "height": 1037 }
]
```

保存後は本体で2秒の直前・直後をコマ送りし、構図の切り替わりと字幕の位置を確認する。カメラ変更は018の同じ矩形を基準に、向き、見切れ、リセット後の視点を確認する。音声・動作付きの素材では、カット境界をまたぐ発話と表情の連続性も再生して確認する。

### 3D・2Dの判定

`recotte_list_characters` と `recotte_list_timeline`（立ち絵）の `modelType` は `3D`、`2D`、`unknown` のいずれか。カメラ編集には `3D` と編集可能な静的 Camera が必要。ロックも考慮した可否は `canSetCamera` で確認できる。

Coreは標準の `Program Files/RecotteStudio/models` のモデル定義をプロセス内で初回に読み込む。RSP v1（非暗号化）は内部の `info.json`、v2 は公開ヘッダーの `contents-info` を参照する。確認した3Dパックは `model-file` が `.smodel` を指し、2Dパックは `image-files` を持つ。話者登録のキーとモデルファイル名を照合する。標準フォルダーへのモデル追加後はMCPサーバーを再起動する。

インストール先のモデルがない環境では同梱の確認済み41件の対応表を利用する。カタログにないモデル、標準のモデルフォルダー以外への参照、キーの不一致、未対応のモデル定義は `unknown` とする。

## 表示時間と矩形

`recotte_list_timeline` で対象の `objectType: "Speaker Character"` と `layerIndex`、`objectKey` を取得します。`capabilities.canMove` が表示時間、`capabilities.canSetBounds` が位置・サイズを変更できるかを表します。

次の操作を `recotte_preview_operations` で確認し、`recotte_apply_operations_and_save_copy` などの `operations` に渡します。対象IDは実際の一覧の値に置き換えてください。

```json
[
  {
    "type": "moveTimelineObject",
    "target": { "layerIndex": 1, "objectKey": 1000 },
    "start": 2,
    "end": 12
  },
  {
    "type": "setObjectBounds",
    "target": { "layerIndex": 1, "objectKey": 1000 },
    "x": 100,
    "y": 50,
    "width": 400,
    "height": 800
  }
]
```

この例では2秒から12秒まで立ち絵を表示し、左上を (100, 50)、サイズを400×800ピクセルにします。縦横比を保つには幅と高さを同じ比率で変えてください。`setObjectBounds` で省略した値は維持されます。

立ち絵の表示時間を変えても同じレイヤーの台詞・表情・動作の時刻は変わりません。終端に付いたフェードアウトは新しい終端に追従します。新しい長さに収まらないエフェクトがある場合は `RC4302` で失敗します。終了時刻は開始時刻より後にしてください（`RC4301`）。レイヤーやタイムラインのロックは尊重し（`RC4207`）、プレビュー用ロックは保持したまま編集します。キーフレーム付きの位置・サイズの変更は `RC4912` で失敗します。
