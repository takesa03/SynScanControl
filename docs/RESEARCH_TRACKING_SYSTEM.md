# 既存の追尾システム調査メモ（SatelliteTracker / SynScan Pro / PreviSat）

調査日: 2026-11-22
対象: `関連資料/` に置かれた実運用中のアプリとデータ
関連: [PLAN_ISS_AUTOGUIDE.md](PLAN_ISS_AUTOGUIDE.md)

---

## 1. 実運用の構成（判明した事実）

```
PreviSat ──(CSV エフェメリス: 0.1 秒刻みの RA/Dec)──▶ SatelliteTracker v0.25
                                                        │ SynScan App Protocol (UDP/TCP 11881)
                                                        │  ・軌道点列をまとめて送信 (TrackTrailPoints)
                                                        │  ・オフセットボタン → MoveAxis
                                                        ▼
                                                  SynScan Pro 2.6.11 (Wave100i 向け)
                                                        │
                                                        ▼
                                                  Sky-Watcher Wave100i 架台
```

**要点:** 追尾の実行主体は SatelliteTracker ではなく **SynScan Pro** です。SatelliteTracker は軌道点列をあらかじめ SynScan Pro に送り込み、その後は状態の監視と、ユーザーのオフセット操作の中継をしています。

---

## 2. SatelliteTracker（`関連資料/SatelliteTracker_025`）

| 項目 | 内容 | 根拠 |
|---|---|---|
| 製品 | "Satellite Tracker" 0.25.0.0、Copyright © 2022 Sky-Watcher | ファイルのバージョン情報 |
| 実行環境 | .NET Core 3.1 WinForms（`Microsoft.WindowsDesktop.App 3.1`） | `SatelliteTracker.runtimeconfig.json` |
| 架台との通信 | SynScan App Protocol（TCP/UDP）で SynScan Pro と通信する。装置探索あり、IP 固定指定可、タイムアウト・リトライ設定あり | 型 `SwMount`、`TCPComm`/`UDPComm`、`FmMountSettings` |
| 使用コマンド（文字列） | `TrackTrailPoints`、`TrackTrailPointsStatusGet`、`StopTrackingTrailPoints`、`TrailPointsTestRunCountDownSet`、`RightAscensionDeclinationGet`、`SWMountClockGet`、`SyncSWMountClock`、`MoveAxis`、`ServerVersion` | アセンブリのユーザー文字列 |
| 入力ファイル | ヘッダー行 + 4 列（時刻 UTC、距離、RA、Dec）。2 点以上、時間間隔が正であること。J2000/JNow 切替あり。時間間隔の上書き設定あり | `SatFileLoader` のエラーメッセージ、`CbJ2000`、`CbOverrideInterval` |
| オフセット操作 | `GbOffset` グループ内の方向ボタン 4 個（`BtnD1p`/`BtnD1n`/`BtnD2p`/`BtnD2n` = 軸 1/2 の ±）と速度ボタン（`BtnSlewSpeedN`/`P`）。押下中だけ動く（`BtnD_MouseDown`/`MouseUp`）。**キーボードでも操作可**（`BtnD_KeyDown`/`KeyUp`）。速度は 0〜9 の 10 段階と見られる（フィールド名 `SlewSpeedX_Index09`） | 型 `FmMain` のメンバー名、`BtnD_Info { Index, Axis, Sign }` |
| 架台時計 | 架台時計の読み取りと PC 時刻への同期ボタンがある | `BtnMountClockRead`/`Set`、`SyncSWMountClock` |
| カメラ | ASCOM カメラで、追尾中に一定周期で FITS を撮影できる（RA_PNT/DEC_PNT をヘッダーに記録） | `CameraSubTask`、FITS キーワード |
| ログ | 追尾ログ（`Tracking Log {0}\`、`Log.txt`、時刻 UTC/Local と RA/Dec の CSV） | ユーザー文字列 |
| 起動オプション | 起動時に CSV を読み込んで送信開始できる（`Load 'my sat.csv' and start sending data at program launch`） | `CliOption`（InFile、Epoch、Countdown、Start） |

内部構造は、アセンブリのメタデータ（型名・メンバー名・文字列リソース）だけから読み取りました。処理内容（逆コンパイル結果）は見ていません。そのため、「オフセットボタンが `MoveAxis` を送る」は名前からの推定です。

**既存コードへの影響:** `SatelliteTracker_util.FindTargetButton` は、ウィンドウタイトル `"Slewing"` と子ボタンの数でボタンを特定しています。SatelliteTracker が WinForms で、ボタンが独立したウィンドウであるため、この方式が成立しています。

---

## 3. SynScan Pro と SynScan App Protocol

| 項目 | 内容 | 出典 |
|---|---|---|
| 版数 | SynScan Pro Windows 2.6.11（Wave100i 向けパッケージ） | フォルダ名 |
| 外部連携 | SynScan Pro が架台に接続した後、他のアプリが TCP/UDP で「テザリング」接続できる。**複数のアプリが同じ SynScan Pro に同時接続できる** | 同梱ヘルプ `collaborate-with-third-party-software.html` |
| 注意事項 | 複数インスタンスから同時に動作制御（GOTO、スルー、追尾）をしてはいけない。読み取りは安全 | 同梱ヘルプ `multiple-controllers-controlling-same-mount.html` |
| プロトコル | **SynScan App Protocol**（旧称 SynScanMobile Command Set）。ポートは UDP/TCP 11881（2.3.3 以降は変更可）。ASCII テキストで、枠組みなし。`<コマンド名>,<引数>,...` 形式 | Sky-Watcher 公式文書 `synscan_app_protocol_20250930.pdf` |
| コマンド体系 | ASCOM ITelescopeV3 のメンバーと 1 対 1 対応。メソッド名がそのままコマンド名、プロパティは名前 + `Get`/`Set`。enum は整数（例 `axisSecondary = 1`）。応答は `Ok`/`Error`/`Unknown`/`Unimplemented`/`InvalidOperation`/`InvalidValue` | 同上 |
| 例 | `TrackingGet` → `Ok,TrackingGet,0`、`SlewToCoordinatesAsync,12.45,45.89`、`RightAscensionDeclinationGet` → `Ok,RightAscensionDeclinationGet,<RA時>,<Dec度>`、`AzimuthAltitudeGet` | 同上 |
| 応答遅延 | Wi-Fi 品質が悪いと最大 800 ms 程度。クライアントはタイムアウト処理が必要 | 同上 |
| 衛星追尾コマンド | 本文書には無い。「Satellite Tracker のソースパッケージに記載」とある | 同上 |
| ASCOM ドライバ | 「SynScan App Driver」（旧 SynScanMobile Telescope）は同じプロトコルで SynScan Pro と通信する。複数の ASCOM クライアントが同時接続可能 | ヘルプ、公式文書 |
| アライメント | 同梱の SharpCap スクリプトが、プレートソルブ → ASCOM `SyncToCoordinates` で多点のシンクサンプルを自動取得し、全天のポインティングモデルを改善する | `SharpCap scripts/`、`Multi-star alignment.html` |

**MoveAxis について:** ITelescopeV3 の `MoveAxis(axis, rate)` は rate の単位が deg/s です。したがって `MoveAxis,0,0.01` のように、**任意の角速度で連続的に指令できる**と考えられます。SatelliteTracker のボタン操作（10 段階の速度で押している間だけ）よりも、細かい制御ができます。衛星追尾の実行中に別クライアントから `MoveAxis` を送ると、オフセットとして重畳されることを実機で確認しました（2026-11-23、V-1。§6.1）。

---

## 4. PreviSat 追尾データ（`関連資料/PreviSat/20261102T2011_20261102T2024_025544.csv`）

STK 形式の 4 列 CSV（`Time (UTCG)`, `Range (km)`, `Right Ascen (deg)`, `Declination (deg)`）です。ファイル名の 25544 は ISS の NORAD 番号です。

| 項目 | 値 |
|---|---|
| 期間 | 2026-11-02 20:11:47.5 〜 20:23:11.3 UTC（683.8 秒、6,839 点） |
| 間隔 | 0.1 秒 |
| 最接近 | 461.5 km（20:17:25 UTC） |
| 最大角速度（合成） | **0.92 °/s**（最接近時） |
| 最大の赤経方向角速度 / 赤緯方向角速度 | 0.82 °/s / 0.56 °/s |
| 最大角加速度 | 約 0.009 °/s²（赤緯）。変化は滑らか |
| ISS の見かけの大きさ（約 109 m） | 49″（最接近）〜 9″（遠方 2,495 km） |

時刻の推移（1 分ごと）:

| UTC | 角速度 °/s | 距離 km |
|---|---|---|
| 20:11:47 | 0.06 | 2437 |
| 20:13:47 | 0.10 | 1615 |
| 20:15:47 | 0.30 | 835 |
| 20:16:47 | 0.69 | 534 |
| 20:17:47 | 0.82 | 488 |
| 20:18:47 | 0.37 | 747 |
| 20:20:47 | 0.11 | 1512 |
| 20:22:47 | 0.07 | 2332 |

**時刻誤差と位置誤差の関係（最大角速度 0.92 °/s 時）:**

| 時刻のずれ | 軌道方向の位置ずれ |
|---|---|
| 10 ms | 0.55′ |
| 50 ms | 2.75′ |
| 100 ms | 5.5′ |
| 500 ms | 27.5′ |

### 分析から分かること

1. **ずれの主成分は軌道方向（時刻誤差）になりやすい。** 架台時計や PC 時刻、軌道要素（TLE）の鮮度のずれは、そのまま「進み・遅れ」として現れます。ずれの大きさは角速度に比例し、最接近の前後約 2 分で急に大きくなります。
2. **アライメント誤差は、主に軌道に直交する方向と方位依存のずれとして現れます。** 空のどこを通るかで変化します。
3. 補正制御は、**時間とともに大きさが変わるずれ**を追いかける必要があります。比例制御だけでは定常偏差が残るため、積分要素や、エフェメリスから軌道方向を求めて軌道方向と直交方向に分解する制御が有効です。
4. 最接近前後の 2〜3 分間が最も難しく、かつ最も撮影価値が高い区間です。

---

## 5. 実撮影の記録動画（`関連資料/Timeline 1.mp4`）

1920x1080、60 fps、204 秒の画面記録です。上半分が PC 画面、下半分が観測所の監視カメラ映像です。画面右上の時計は 2026/11/03 05:15:39〜05:19:03 JST（= 11/02 20:15:39〜20:19:03 UTC）を示しており、第 4 章の PreviSat データと**同じパス**の最接近前後 3.4 分を記録したものです。

### 5.1 画面構成と機材（画面表示から読み取り）

| 画面上の位置 | 内容 |
|---|---|
| 左（大） | SharpCap Pro 4.1.14310（1 つ目）— **メインカメラ Player One Mars-C II（IMX662）**。ターゲット名 "ISS" で録画中、約 32 fps |
| 中央上（小） | SharpCap Pro（2 つ目）— **ガイドカメラ QHY5III462C（QHYCCD）**。赤い照準マークを重ねてプレビュー表示のみ。表示は約 5.5 fps（28 分 40 秒で 10,701 フレーム）。ユーザーによると、PC の負荷を抑えるために**フレームレートを低めにし、クロップモードでセンサーの中央部だけを切り出している**。レンズはズームレンズで、**広角寄り**に設定している |
| 中央下 | SynScan Pro 2.6.11（"Tracking Satellite" 表示、進捗 1722/4984 など） |
| 中央右 | SatelliteTracker（Slewing のオフセットボタン群） |
| 右 | プラネタリウムソフト（ISS の位置表示） |

### 5.2 ISS の位置の推移（10 fps で抽出し、明るい領域の重心を計算）

メイン画面の様子（5 秒ごとに目視確認）:

- 05:15:39〜05:16:20 ごろ: ISS は画面中央付近。SharpCap の X 字の照準が表示されている。
- 05:16:20〜05:17:30 ごろ（最接近 05:17:25 の前後）: ISS が中央から画面の半分程度まで大きく振れる。上端で見切れかけるフレームがある。
- 05:17:30〜05:18:40 ごろ: 画面下側へ偏った状態が続き、徐々に左下へずれる。
- 05:18:45 以降: メイン画面から外れる。

ガイド画面の様子:

- 05:15:39〜05:18:50 の間、ISS は**照準の中心からほとんど動かない**（表示上 190 px 幅の画面で、中央値 8 px）。
- 05:18:55 以降は、鏡筒がドームのスリット（構造物）にかかり、映像が遮られる。

数値（画面表示上のピクセル）:

| 項目 | メイン | ガイド |
|---|---|---|
| 表示サイズ | 約 486×360 px | 約 190×204 px |
| 0.1 秒あたりの移動量 | 中央値 6.8 px、95% 値 37 px | 中央値 0.56 px、95% 値 3.7 px |
| 1 秒間の移動量の比（メイン / ガイド、表示上） | 約 11 倍 | — |

ガイドはクロップモードで一部を切り出して表示しているため、表示上の比 11 倍をセンサー上のピクセル比に換算するには、クロップサイズと SharpCap の表示倍率が必要です（メインは 1920 px 幅を約 1/4 で表示と推定）。正確な比は、ガイドの焦点距離（ズーム位置）、画素サイズ（IMX462: 2.9 µm、IMX662: 2.9 µm）、メインの焦点距離から計算するのが確実です。

### 5.3 分かったこと

1. **メインで大きくずれている間も、ガイドでは中心からほとんど動いていません。** ガイドの映像を SharpCap の縮小表示で見る限り、メインのずれは数ピクセルにしか見えません。ユーザーの「メインカメラの映像で判定したほうがよいかもしれない」という見立ては、データからも支持されます。
2. ガイドは広角寄りのズームで広い範囲を写しているため、1 画素あたりの角度が大きく、メイン級の精度は原理的に出しにくい構成です。一方で、**捕捉段階と、メインから外れたときの復帰**には広い視野が必要で、ガイドの役割はそこにあります。ガイドを本アプリで画素単位・サブピクセル精度で処理すれば、SharpCap の縮小表示で見るよりは細かくずれを測れます。
3. ずれが大きくなるのは最接近の前後で、第 4 章の分析（時刻誤差の影響が角速度に比例）と一致します。
4. メイン映像では、ISS の像の向きが時間とともに回転して見えます（ISS の姿勢と見る方向の変化による。架台のモードとの関係は未確認）。検出処理は、形や向きに依存しない方式（明るい領域の重心）にする必要があります。
5. ガイド用の SharpCap は、負荷を抑えるために約 5.5 fps・クロップで運用されています。本アプリでガイドカメラを直接制御すると、SharpCap 1 つ分の表示・処理負荷がなくなります。そのぶん、クロップした小さな ROI でフレームレートを上げても、PC 全体の負荷は今より増えない見込みです（メインの SharpCap 録画への影響は Phase 1 で実測する）。

---

## 6. 検証が必要な項目（Phase 0 で実機確認）

試験ツールと具体的な手順: [TEST_V1_MOVEAXIS.md](TEST_V1_MOVEAXIS.md)

| ID | 検証内容 | 方法 |
|---|---|---|
| V-1 | 衛星追尾（TrackTrailPoints）の実行中に、**別クライアント**から `MoveAxis` を送ったとき、オフセットとして重畳されるか、追尾が止まるか | 日中、地上の遠景や架空のパスで、試験用の CSV を `TestStartTime` 機能付きで実行し、UDP で `MoveAxis` を送る |
| V-2 | `MoveAxis` の rate の単位・上限・分解能、`MoveAxis,<axis>,0` でオフセット移動だけが止まること | 同上 |
| V-3 | SatelliteTracker のオフセットボタンが送る rate の値（速度段階 0〜9 と deg/s の対応） | 通信をキャプチャする（UDP なら Wireshark で 11881 番を観察） |
| V-4 | `MoveAxis` で加えたオフセットが、ボタンを離した後も保持されるか（位置オフセットとして累積するか） | 同上 |
| V-5 | 指令から架台が反応するまでの遅延（USB/Wi-Fi 接続の違い） | 指令時刻とガイド映像の動き始めを比較 |
| V-6 | 時刻同期の精度（PC の NTP 同期状態、架台時計の同期後のずれ） | `SWMountClockGet` と PC 時刻の比較 |
| V-7 | Satellite Tracker のソースパッケージ（Sky-Watcher 配布）の入手と、衛星追尾コマンドの仕様確認 | Sky-Watcher の SynScan App ダウンロードページ |

### 6.1 結果（2026-11-23、USB 接続、SynScan Pro 2.6.11、詳細は TEST_V1_MOVEAXIS.md §4）

| ID | 結果 |
|---|---|
| V-1 | **重畳する（案 C 成立）。** 追尾中に別クライアントから送った `MoveAxis` はパルス中だけ追尾に上乗せされ、追尾は止まらない。`MoveAxis,<axis>,0` を送っても追尾は変わらない |
| V-2 | rate の単位は **deg/s**、指令と実測の比は 1.00（0.01〜1.0 deg/s）。0.001 deg/s でも動く。1 deg/s でも動き出し・停止はサンプル 1 つ（200 ms）以内で惰走なし。1 deg/s 超は未試験 |
| V-3 | SatelliteTracker は **TCP で 11881 番**（SynScan App プロトコルの TCP/UDP 共通ポート）に接続する。11882 は別の「SynScan Communication Protocol」。ボタンは押下時に rate、離した時に rate 0 を 1 回ずつ送る（繰り返しなし）。速度段階 0〜9 は恒星時の 0.5、1、8、16、32、64、128、400、600、800 倍（段階 9 = 3.34 deg/s）。追尾中のボタン操作も追尾に重畳する |
| V-4 | **オフセットは位置として保持・累積する。** 24 分角のパルスはそのまま残り、SatelliteTracker が元の軌道へ引き戻すことはない |
| V-5 | 指令から動き出しまで約 10〜40 ms（`AzimuthAltitudeGet` で読んだ値、USB）。停止側も同程度。運用は USB のみで、Wi-Fi は測定対象外 |
| V-6 | 架台時計は `SWMountClockGet` で Unix ms を返し、SatelliteTracker の同期後は PC − 17 ms とよくそろう。**ただし PC 時刻が NTP（3 サーバー）に対して約 0.2 s ずれていた**（最後の同期から約 1 時間 50 分）。0.2 s は ISS で約 11 分角。撮影直前の PC 再同期 → 架台時計の同期が必要 |
| V-7 | **任意に変更（2026-11-23）。** 本アプリは `MoveAxis` と問い合わせしか送らず、追尾中の `MoveAxis` の挙動は V-1〜V-4 の実測で分かったため。残る価値は `TrackTrailPointsStatusGet` の意味（追尾中も 0）を知り、追尾中・パス終了を検出することだけ。必要になったら、ソースを探すか、試験走行の前・中・後の応答を記録して調べる |

その他：試験走行を開始すると、SynScan Pro は架台をパスの始点へ自動で導入する。追尾中も `TrackTrailPointsStatusGet` は 0 を返した（状態の意味は未確認）。

---

## 参考

- [Sky-Watcher Application Development（SynScan App Protocol の配布ページ）](https://skywatcher.com/download/manual/application-development/)
- SynScan Pro 同梱ヘルプ: `satellite-tracking.html`、`collaborate-with-third-party-software.html`、`multiple-controllers-controlling-same-mount.html`
