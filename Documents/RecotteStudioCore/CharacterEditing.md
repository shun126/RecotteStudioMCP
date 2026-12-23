# 立ち絵の表示時間・位置・サイズ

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

## カットごとに立ち絵を分割する

ドラマのようにカットごとに立ち絵の位置や大きさを変えるには、`splitSpeakerCharacter` で立ち絵を分割してから、分割した部分ごとに `setObjectBounds` を指定します。`recotte_list_timeline` の `capabilities.canSplit` が分割できるかを表します。

```json
[
  {
    "type": "splitSpeakerCharacter",
    "target": { "layerIndex": 1, "objectKey": 1000 },
    "at": [4.5, 9]
  }
]
```

この例では、0〜15秒に表示している立ち絵を 0〜4.5秒、4.5〜9秒、9〜15秒の3つに分けます。

- 最初の部分は元の `objectKey` のままです。2つ目以降は同じレイヤーに新しい `Speaker Character` として追加され、結果の `createdObjectIds` に時刻順で入ります。
- どの部分も、分割前と同じ位置・大きさ・回転・反転・カメラ・初期動作で始まります。
- 部分を合わせると元の表示時間と同じになるため、台詞・表情・動作は動きません。
- `at` は秒単位で昇順に並べ、立ち絵の表示時間の内側に置きます。どの部分も1フレーム以上の長さが必要です。

分割した後の部分は、同じ呼び出しの中では `objectKey` が分からないため、分割したコピーを保存してから次の呼び出しで構図を指定します。

```json
[
  { "type": "setObjectBounds", "target": { "layerIndex": 1, "objectKey": 1000 }, "x": 200, "y": 300, "width": 520, "height": 540 },
  { "type": "setObjectBounds", "target": { "layerIndex": 1, "objectKey": 1005 }, "x": 560, "y": 80, "width": 800, "height": 830 },
  { "type": "removeTimelineObject", "target": { "layerIndex": 1, "objectKey": 1006 } }
]
```

この例では、最初のカットを引き、2つ目を寄りにし、3つ目のカットではこのキャラクターを映しません（`1005` と `1006` は `createdObjectIds` の値に置き換えてください）。

エフェクトは、まるごと収まる部分に、時刻を保ったまま移ります。終端に付いたフェードアウトは最後の部分の終端に付きます。次の場合は何も変えずに失敗します。

| コード | 理由 |
| --- | --- |
| `RC4951` | 対象が `Speaker` レイヤーの `Speaker Character` ではない |
| `RC4952` | 分割時刻が無い、表示時間の外にある、昇順でない、または1フレームより短い部分ができる |
| `RC4953` | 立ち絵のプロパティかエフェクトがキーフレームで動いている |
| `RC4954` | エフェクトが分割時刻をまたぐ、または最後の部分より長いフェードアウトがある |
| `RC4955` | 新しい `objectKey` を割り当てられない |
| `RC4303` | トランジションなど、同じレイヤーの別のオブジェクトが立ち絵につながっている |
| `RC4207` | 立ち絵かレイヤーがロックされている |

分割すると、1つの話者レイヤーに複数の `Speaker Character` が並びます。この状態を Recotte Studio で開いたときの表示は、まだ確かめていません。

## 表示時間を変えたときの動作

立ち絵の表示時間を変えても同じレイヤーの台詞・表情・動作の時刻は変わりません。終端に付いたフェードアウトは新しい終端に追従します。新しい長さに収まらないエフェクトがある場合は `RC4302` で失敗します。終了時刻は開始時刻より後にしてください（`RC4301`）。レイヤーやタイムラインのロックは尊重し（`RC4207`）、プレビュー用ロックは保持したまま編集します。キーフレーム付きの位置・サイズの変更は `RC4912` で失敗します。
