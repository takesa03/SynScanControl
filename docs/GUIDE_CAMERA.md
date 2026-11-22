# 映像入力基盤（Phase 1〜2）

[PLAN_ISS_AUTOGUIDE.md](PLAN_ISS_AUTOGUIDE.md) の Phase 1「カメラ基盤と QHY 対応」と Phase 2「映像入力の拡充」で作った部分の説明です。既存の `open()` / `take()`（SVBONY 専用、最初の 1 台を開く）とは別の、新しい C API（`gc_*`）です。既存の API は移行期間として残しています。

カメラ（ガイド）、ウィンドウ取り込み（SharpCap のメイン表示）、SER ファイルの再生を、すべて同じ「カメラ」として扱います。後の検出（Phase 3）は、映像源の種類を気にせず同じ経路でフレームを受け取れます。

## 1. 構成

```
SynScanControl.exe (C#)
 ├─ FormGuideCamera.cs      … 映像入力画面。メイン画面下の「ガイド映像（新）…」「メイン映像（取り込み）…」で、
 │                             役割ごとに 1 つずつ開く（同時に開ける）。ウィンドウ選択ダイアログ（WindowPickerDialog）も含む
 ├─ VideoSession.cs         … 映像源 1 つ分の処理（開閉、設定の適用、ROI、照準点、検出、録画）。役割ごとに 1 つ。画面はこれを使う（U1）
 ├─ VideoSourceSettings.cs  … 映像源ごとの設定の保存（%APPDATA%\SynScanControl\video_sources.txt）
 └─ GuideCameraDll.cs       … P/Invoke 定義とラッパー GuideCamera（tools/GuideCamTest からもリンク）
        │ gc_*（GuideCameraApi.h、extern "C"、API 版 2）
SVBONYDLL.dll (C++)
 ├─ GcEngine.cpp   … C API、映像源ごとの取得スレッド（CameraSession）、録画（Recorder）、SDK の DLL 読み込み
 ├─ GcCamera.h     … 内部インターフェース ICamera / ICameraProvider、SerWriter
 ├─ GcQhy.cpp      … QHYCCD（qhyccd.dll）
 ├─ GcSvbony.cpp   … SVBONY（SVBCameraSDK.dll）
 ├─ GcSim.cpp      … 模擬カメラ "SIM:0"（1920x1080 モノクロ、明るい点が円を描いて動く）
 ├─ GcWindow.cpp   … ウィンドウ取り込み "WIN:..."（Windows Graphics Capture、C++/WinRT、このファイルだけ C++17）
 └─ GcSer.cpp      … SER の再生 "SER:..." と書き出し（SerWriter）
```

### 映像源の ID

| ID | 映像源 | 一覧 |
|---|---|---|
| `QHY:<QHY の ID>` | QHYCCD のカメラ | `gc_EnumerateCameras` |
| `SVB:<シリアル>` | SVBONY のカメラ | 同上 |
| `SIM:0` | 模擬カメラ | 同上 |
| `WIN:0x<HWND>` | 指定したウィンドウ（開き直すと HWND が変わる） | `gc_EnumerateWindows` |
| `WIN:title=<タイトルの一部>` | タイトルにその文字列を含む最初のウィンドウ（大文字小文字は ASCII のみ区別しない）。**設定の保存にはこちらを使う** | 同上 |
| `SER:<パス（UTF-8）>` | SER ファイルの再生 | なし（ファイルを選ぶ） |

### 設計上の決まり

- **カメラは ID 文字列で開く。** 「最初に見つかったカメラを開く」動作はありません（FR-C4）。
- **各社 SDK の DLL は実行時に `LoadLibrary` で読み込む。** DLL が無いメーカーは一覧に出ないだけで、他は動きます（FR-C8）。探す順は「SVBONYDLL.dll のフォルダ → `gc_AddSdkSearchDir` で追加したフォルダ → 通常の DLL 検索順」です。
  - 既存コードが静的リンクしている `SVBCameraSDK.dll` も遅延ロード（`/DELAYLOAD`）にしたので、無くても SVBONYDLL.dll は読み込めます（既存の `open()` を呼ぶと失敗する）。
- **`gc_Open` はその ID のメーカーだけを読み込み・走査する。** 他社の SDK には触れません。`gc_EnumerateCameras` は全メーカーを走査しますが、本アプリで開いているカメラがあるメーカーは再走査しません。
- **ウィンドウと SER は同じ ID を何度でも開ける。** 1 本の動画から「メイン領域」と「ガイド領域」を別々に取り込むためです。カメラは同じ ID を 2 回開けません。
- **取得は映像源ごとの専用スレッド。** 取得中の設定変更（露出、ゲイン、ROI など）はコマンドとして取得スレッドに渡し、フレームの合間に実行します。取得中に ROI を変えると、内部で取得を止めて設定して再開します。
- **最新フレーム方式。** 読み出されなかったフレームは次のフレームで上書きされ（統計の「上書き」）、遅延は溜まりません。
- **出力は 8bit 1 チャンネル固定。** カラーカメラは RAW（デベイヤーなし）。ベイヤー配列は `GcFrameInfo.bayer` で返します。ウィンドウ取り込みと RGB の SER は輝度（Y = 0.30R + 0.59G + 0.11B）にします。
- **fps 上限はソフトウェア。** カメラは上限より速く転送し続けるので、USB 帯域を抑えたいときは露出を長くするか、QHY の USB トラフィック（大きいほど遅くなる）、SVBONY の速度モードを使います。
- **フレームの時刻。** `qpcMs` は Stopwatch と同じ時間軸です。カメラは SDK から受け取った時刻、ウィンドウ取り込みは **DWM が画面を合成した時刻**（WGC の SystemRelativeTime）、SER 再生は再生した時刻です。`utcFileTime` は SER 再生では**記録時の時刻**を返します。

### ウィンドウ取り込み（FR-M1〜M4）

- Windows Graphics Capture で、指定したウィンドウの表示を GPU から取り込みます。**他のウィンドウに隠れていても取り込めます。最小化すると取り込めません**（フレームが止まる）。
- 取り込む画像は「枠とタイトルバーを含むウィンドウ全体」で、ROI はその座標で指定します。画面の表示倍率（Windows の拡大率）が 100% でなければ、ウィンドウの論理サイズより大きくなります（150% なら 1.5 倍）。
- **ROI の大きさは設定した時点で固定します。** ウィンドウの大きさが変わっても出力の大きさは変わらず、はみ出した部分は黒になります。現在の大きさは統計の `sourceWidth/sourceHeight` で分かり、画面は「領域を決めたときと大きさが違う」ことを赤字で知らせます（FR-M4。SharpCap の表示倍率（Zoom）の変化はウィンドウの大きさが変わらないので、これでは分かりません。Phase 3〜4 で像の大きさから検出する予定）。
- 取り込み枠（黄色い枠）とマウスカーソルは、OS が対応していれば消します（Windows 11 で確認）。
- ウィンドウが閉じられると、取得がエラー（「ウィンドウが閉じられました」）になり、統計のエラー数が増え続けます。開き直してください。
- ウィンドウの一覧（`gc_EnumerateWindows`）は、表示中でタイトルがあるトップレベルウィンドウです（ツールウィンドウ、非表示の UWP、本アプリ自身は除く）。

### SER の録画と再生（FR-L2、FR-L3）

- `gc_StartRecord(handle, path)` で、取得したフレームを SER に書きます。書き込みは別スレッドで、64 フレーム分を超えて溜まると捨てて `recordDropped` に数えます（取得は止めない）。ROI を変えてフレームの大きさが変わると、それ以降は録画しません（同じく `recordDropped`）。
- SER の中身: 8bit、モノクロまたはベイヤー（ColorID 8〜11）、末尾に各フレームの UTC 時刻。Instrument 欄は "SynScanControl"。
- 再生（`SER:<パス>`）は、末尾の時刻があればその間隔で、無ければ 30 fps で出します。最後まで再生すると先頭に戻ります。`GC_CTL_PLAY_SPEED`（速度）と `GC_CTL_PLAY_POSITION`（次のフレーム番号）を変えられます。ROI とビニング（モノクロのみ）も使えます。
- 16bit の SER はリトルエンディアンとして読み、上位 8bit にします（SharpCap などに合わせ、ヘッダーの LittleEndian 欄は見ない）。

### 統計（`gc_GetStats`）

| 項目 | 意味 |
|---|---|
| 取得 fps | 直近 1 秒に映像源から受け取ったフレーム数 |
| 上書き | 読み出される前に次のフレームで上書きされた数。表示や処理が取得より遅いときに増える（正常） |
| SDK 落ち | SDK が報告する取りこぼし（SVBONY のみ。他は `-`） |
| エラー | 取得呼び出しがエラーを返した回数 |
| SDK ms | 取得呼び出しにかかった時間の平均（QHY はポーリング待ち、ウィンドウは GPU からの読み出しを含む） |
| 遅延 | フレームの時刻から読み出しまでの時間。ウィンドウ取り込みでは画面合成からの遅延を含む |
| 録画 | 録画中か、録画した枚数、録画できなかった枚数 |
| ウィンドウ | 取り込み元のウィンドウの現在の大きさ |

## 2. 映像入力画面

メイン画面下の 2 つのボタンで開きます。「ガイド映像（新）…」と「メイン映像（取り込み）…」は役割が違うだけで同じ画面です。最近使った映像源は役割ごとに一覧の先頭に出ます。

| 操作 | 内容 |
|---|---|
| 一覧 → 開く | カメラ（「カメラ一覧更新」で探す）か、最近使った映像源を開く。カメラは開く前に確認する |
| ウィンドウ… | 取り込むウィンドウを選ぶ。既定は「タイトルの一部で指定」（次回もウィンドウを探し直して同じ設定を使う）。SharpCap なら `SharpCap` だけにしておくとよい |
| SER… | SER ファイルを再生する |
| 領域をドラッグで選ぶ | 全体を表示し（止まっていれば取得を始める）、プレビュー上でドラッグした範囲を ROI にする（FR-M2）。もう一度押すとやめて元に戻す |
| 照準点をクリック | クリックした位置を照準点にする（FR-V7。緑の十字）。全画面座標（ビニング前）で保存するので、ROI を変えても位置は変わらない。「照準を中心に」は ROI の中心にする |
| 録画… / 録画停止 | SER に録画する（既定の保存先はビデオ\SynScanControl） |
| 再生速度 | SER 再生のときだけ有効 |

- 青い破線の十字は表示中の画像の中心です（メインでは補正の目標の既定値）。
- 映像源ごとに ROI、ROI を決めたときのウィンドウの大きさ、照準点、取得上限 fps、露出・ゲイン・USB・再生速度を保存し、次に開いたときに戻します（FR-C7、FR-M2）。保存先は `%APPDATA%\SynScanControl\video_sources.txt` です（テキストなので手で消してもよい）。

## 3. SDK の DLL の置き方

| メーカー | DLL | 置き場所 |
|---|---|---|
| QHYCCD | `qhyccd.dll`（x64） | `lib\x64\qhyccd.dll` に置くと、ビルド時に出力フォルダへコピーされる |
| SVBONY | `SVBCameraSDK.dll`（x64） | `lib\x64\`（既存） |
| Player One | `PlayerOneCamera.dll` | `lib\x64\`（Phase 5 で対応予定。コピーだけ準備済み） |

- 公式 SDK は計画書の「参考（SDK の入手先）」から入手します。版数とライセンスを確認してから `lib\x64\` に置いてください（リポジトリに含めるかは未決事項）。
- **開発中の確認だけなら、SharpCap 同梱の DLL を読ませることもできます。** 映像入力画面の「SDK フォルダ追加…」で `C:\Program Files\SharpCap 4.1 (64 bit)` を選ぶか、試験コンソールで `--sdk-dir` を指定します。2026-11-22 時点の同梱版は qhyccd.dll 25.3.24（x64、依存はシステム DLL のみ）で、使う関数はすべて公開されていることを確認済みです。
- ウィンドウ取り込みと SER は OS の機能と内蔵の処理だけで動きます（追加の DLL は不要）。

## 4. 試験コンソール（tools/GuideCamTest）

```powershell
Set-Location D:\Original\Claude\SynScanControl
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" SynScanControl.sln /p:Configuration=Release /p:Platform=x64 /m
dotnet build tools\GuideCamTest -c Release
```

```powershell
.\tools\GuideCamTest\bin\Release\net8.0\GuideCamTest.exe run SIM:0 --seconds 10
```

| コマンド | 内容 |
|---|---|
| `list [--sdk-dir <dir>]` | SDK の読み込み状態と、接続中のカメラの ID 一覧（全メーカーを走査する） |
| `windows` | 取り込めるウィンドウの一覧（`WIN:0x...` の ID、大きさ、プロセス名、タイトル） |
| `run <ID> [--roi x,y,w,h,bin] [--exp us] [--gain n] [--usb n] [--speed n] [--fps-limit n] [--read-fps n] [--seconds n] [--save f.pgm] [--record f.ser] [--play-speed x]` | 取得して 1 秒ごとに統計（取得 fps、上書き、SDK 落ち、遅延、CPU 使用率、最大輝度の位置）を表示 |
| `stress <ID> [--seconds n]` | 取得中に別スレッドから ROI・露出（対応していれば）・fps 上限・停止/再開・検出の設定を変え続け、不正なフレームや検出結果、エラーが無いかを確かめる |
| `detect <ID> [--mode point\|extended] [--p ...] [--csv f] [--once 1] ...` | ISS の検出（Phase 3）。[ISS_DETECTOR.md](ISS_DETECTOR.md) §4 |

既定では `SynScanControl\bin\Release\SVBONYDLL.dll` を使います（`--dll-dir` で変更）。

### 確認結果（2026-11-22、カメラの実機なし）

PC: 論理 32 コア、Windows 11、画面の拡大率 150%。CPU は本アプリ（試験コンソール）のプロセスの使用率を 32 コア換算した値です。

| 試験 | 結果 |
|---|---|
| `run SIM:0`（1920x1080、30 fps、全フレーム読み出し） | 30.0 fps、上書き 0、エラー 0、遅延 平均 0.1 ms、CPU 0.2% |
| `run SIM:0 --roi 500,300,640,480,1 --exp 5000 --fps-limit 50 --read-fps 10` | 取得 50.0 fps（上限どおり）、読み出し 10 fps、残りは上書き、エラー 0 |
| `stress SIM:0 --seconds 8` | 設定変更 78 回、読み出し 608 フレーム、不正フレーム 0、エラー 0 |
| `run "WIN:title=GcCaptureTest" --fps-limit 30 --record win.ser`（試験用ウィンドウ 1202x948、全体） | 30.0 fps、上書き 0、エラー 0、遅延（画面合成から）平均 1.4〜6.9 ms・最大 13 ms、取得呼び出し 2〜5 ms、CPU 0.3〜0.5%。録画 300 枚・落ち 0、SER のサイズはヘッダーから計算した値と一致 |
| 同じウィンドウを 2 つ開く（600x450 bin1 を 30 fps、400x300 bin2 を 20 fps）。途中でウィンドウを 1202x948 → 962x768 に縮める | 30 fps と 20 fps で同時に取得、エラー 0、出力の大きさは変わらず、`sourceWidth/Height` は 962x768 に更新 |
| `stress "WIN:title=GcCaptureTest"` | 設定変更 51 回、不正フレーム 0、エラー 0 |
| 取り込み中にウィンドウを閉じる | 落ちない。取得は止まり、エラー数が増える（「ウィンドウが閉じられました」） |
| `run "SER:win.ser" --roi 100,100,640,480,2` | 記録時と同じ 30 fps で再生、ビニング後 601x474（ROI は範囲内に寄せる）、エラー 0 |
| `stress "SER:win.ser"` | 設定変更 57 回、不正フレーム 0、エラー 0 |
| 映像入力画面（メイン、SER を開いて自動操作） | ドラッグで ROI 300,199 401x302、照準点のクリックで (400, 249)、閉じて開き直すと ROI と照準点が戻る。保存ファイルの中身も確認 |

## 5. 実機・実映像での確認手順

### 5.1 ガイドカメラ（Phase 1 の完了条件）

QHY5III462C（と SVBONY）で行います。**SharpCap が使用中のカメラは指定しないこと。** メインカメラ（Mars-C II）は Player One なので、現状の実装では一覧に出ません。

1. 一覧を確認する（ガイドカメラを SharpCap で開いていない状態で）。
   ```powershell
   .\tools\GuideCamTest\bin\Release\net8.0\GuideCamTest.exe list --sdk-dir "C:\Program Files\SharpCap 4.1 (64 bit)"
   ```
2. 取得を試す（ID は 1. の表示から）。
   ```powershell
   .\tools\GuideCamTest\bin\Release\net8.0\GuideCamTest.exe run "QHY:<ID>" --sdk-dir "C:\Program Files\SharpCap 4.1 (64 bit)" --roi 0,0,640,480,1 --exp 10000 --seconds 20 --save qhy.pgm
   ```
   取得 fps、SDK ms、エラー、CPU を記録する。`--usb` を変えて fps と USB 負荷の関係も見る。
3. `stress "QHY:<ID>"` で、取得中の設定変更に SDK が耐えるかを見る。
4. **NFR-1 の確認:** メインカメラを SharpCap で録画しながら、2. を 5 分以上動かす。SharpCap の dropped フレーム数が増えないことを確認する。増える場合は、ROI を小さく、`--fps-limit` と `--usb` で帯域を下げて再試行し、条件を記録する。
5. アプリ本体の「ガイド映像（新）…」でも同じカメラを開き、プレビューと統計表示を確認する。`--record` か画面の「録画…」で SER に録り、`SER:` で再生できることも確かめる。

### 5.2 動画での試験（Phase 2 の完了条件、FR-L4）

1. `関連資料\Timeline 1.mp4` をメディア プレーヤーで再生する（全画面か、大きめのウィンドウ）。ループ再生にしておくとよい。
2. アプリの「メイン映像（取り込み）…」→「ウィンドウ…」でプレーヤーを選ぶ（タイトルの一部 `Timeline 1` で指定）。
3. 「領域をドラッグで選ぶ」で、動画の中のメインカメラの部分を選ぶ。
4. 「ガイド映像（新）…」でも同じプレーヤーを選び、ガイドの部分を選ぶ。必要なら「照準点をクリック」でガイド上の照準点を決める。
5. 両方の画面で取得 fps（20〜30 fps が目標、NFR-4）、遅延、CPU 使用率を記録する。プレーヤーを他のウィンドウの後ろに回しても取り込めることを確かめる。
6. 両方の画面を閉じて開き直し、ROI と照準点が戻ることを確かめる。

ユーザーのプレーヤーを使わずに試すときは、ffplay で専用のウィンドウを開きます（音なし、ループ）。

```powershell
ffplay -an -loop 0 -x 1280 -y 720 -left 40 -top 40 -window_title GcVideoTest_Timeline "D:\Original\Claude\SynScanControl\関連資料\Timeline 1.mp4"
```

#### 結果（2026-11-22、試験コンソールでの取り込み）

ffplay のウィンドウ（取り込み画像 1284x767、画面の拡大率 150%）を、試験コンソール 2 つで同時に 20〜30 秒取り込みました。動画は 1920x1080 の画面録画で、左上が SharpCap のメイン画像、その右がガイド画像です。

| 項目 | メイン | ガイド |
|---|---|---|
| ID と ROI | `WIN:title=GcVideoTest`、`4,130,320,224` | 同じ ID、`436,116,116,140` |
| 取得 fps（上限） | 30.0（30） | 20.0（20） |
| 上書き・エラー | 0・0 | 0・0 |
| 遅延（画面合成から） | 平均 0.2〜2.7 ms、最大 23 ms | 平均 5〜8.5 ms、最大 25 ms |
| CPU（32 コア換算） | 平均 0.2% | 平均 0.0〜0.1% |
| 写っているもの | ISS の広がった像。位置は動き回り、視野から外れる時間もある（最大輝度 8） | ISS の飽和した点。ほぼ中央 (56,64) にとどまる |

- 取得の途中でプレーヤーを最背面に回しても（他のウィンドウで隠れても）、fps とエラーは変わらない。
- 最初はメインの ROI を `4,104,320,320` にしていたが、SharpCap のメニュー文字が入り、最大輝度がそこになった。**ROI は画像の表示部分だけにすること。** Phase 3 の検出器も、文字や枠を誤検出しない作りにする。
- 手順 2〜4、6（映像入力画面での選択・ドラッグ・照準点・開き直し）は、この日は行っていない。

### 5.3 SharpCap からの取り込み（実運用の前に）

1. SharpCap でメインカメラのプレビューを表示し、表示倍率（Zoom）を運用で使う値に固定する。
2. 「メイン映像（取り込み）…」→「ウィンドウ…」で SharpCap を選び、タイトルの一部を `SharpCap` にする。
3. 画像の表示部分だけを領域に選ぶ。SharpCap のウィンドウは運用中に動かさない、大きさを変えない（変えると赤字の警告が出る）。
4. **NFR-1 の確認:** SharpCap で録画しながら 5 分以上取り込み、dropped フレーム数が増えないことを確認する。

結果は計画書の NFR-1〜4 の目標値を決めるのに使います。

## 6. メーカーを追加するとき

1. `GcXxx.cpp` を作り、`ICamera` と `ICameraProvider` を実装する（`GcQhy.cpp` が手本）。関数は `GetProcAddress` で解決する。列挙に出ない ID（ファイルなど）は `ResolveId` を、同じ ID を複数開けるなら `AllowMultipleOpen` を実装する（`GcSer.cpp` が手本）。
2. `GcCamera.h` に `CreateXxxProvider()` を宣言し、`GcEngine.cpp` の `EnsureProvidersLocked()` に追加する。
3. `SVBONY_DLL.vcxproj` に ClCompile を追加する（新しいファイルは `/utf-8`、プリコンパイル済みヘッダーなしの設定にそろえる。`std::min/max` を使うなら `NOMINMAX` を定義する）。
4. ID の接頭辞（`POA:` など）を決め、このドキュメントの表に追記する。
5. 他のアプリが使用中のカメラを開かない仕組みが SDK にあれば使う（Player One は Phase 5 の課題）。

## 7. 未対応・今後

- ~~検出（Detector）を新しい取得経路につなぐ（Phase 3）。~~ 済み（[ISS_DETECTOR.md](ISS_DETECTOR.md)）。外部から画像を渡して検出だけ行う `gc_DetectImage` も追加した。
- SharpCap の表示倍率の変化の検出（FR-M4。像の大きさの変化から見る）。
- 16bit 出力、デベイヤー表示、カラーでの SER 録画。
- SVBONY SDK の最新版への差し替え（FR-C2）。関数は名前で解決しているので、DLL とヘッダーを差し替えて再ビルドし、`list` と `run` で確認する。
- Player One 対応（Phase 5）。
- ウィンドウが閉じられたときの自動再接続（今は開き直す）。
