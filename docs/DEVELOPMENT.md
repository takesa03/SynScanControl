# SynScanControl 開発ガイド（ビルドと機能追加の手順）

機能の全体像は [ARCHITECTURE.md](ARCHITECTURE.md) を参照してください。

---

## 1. ビルド

### 前提

- Visual Studio 2022 以降（2026-11-22 時点、VS 18 Community でビルドできることを確認済み）
  - ワークロード: 「.NET デスクトップ開発」と「C++ によるデスクトップ開発」（ツールセット v143）
- `opencv/build/include`、`opencv/build/x64/vc15/lib`、`opencv/build/x64/vc15/bin` があること（OpenCV 4.6.0）
- `lib/x64/SVBCameraSDK.lib` と `SVBCameraSDK.dll` があること
- ASCOM Platform 6.5 以上と SynScan Pro（ASCOM ドライバ `ASCOM.SynScanMobile.Telescope`）がインストールされていること（望遠鏡機能を使う場合）

### コマンドラインでのビルド

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" SynScanControl.sln /p:Configuration=Debug /p:Platform=x64 /m
```

`Configuration=Release` にすると Release ビルドになります。プラットフォームは **x64 だけ**がソリューションに定義されています。

### 出力

| 構成 | フォルダ | 主なファイル |
|---|---|---|
| Debug\|x64 | `SynScanControl\bin\Debug\` | `SynScanControl.exe`、`SVBONYDLL.dll`、`SVBCameraSDK.dll`、`opencv_world460d.dll`、ASCOM の DLL |
| Release\|x64 | `SynScanControl\bin\Release\` | 同上（OpenCV は `opencv_world460.dll`） |

### 2026-11-22 に修正したビルド設定

| 変更 | 理由 |
|---|---|
| `SynScanControl.sln` で、Release\|x64 の C# プロジェクト構成を `Release|Any CPU` から `Release|x64` に変更 | 以前は Release の exe が AnyCPU + 32bit 優先（CorFlags で `32BITPREF=1` を確認）になり、32bit プロセスとして起動していました。そのため 64bit の `SVBONYDLL.dll` を読み込めず、`BadImageFormatException` になる状態でした。 |
| `SynScanControl.csproj` の Release\|x64 で、`OutputPath` を `bin\Release\` に変更し、`Prefer32Bit` を false に変更 | `SVBONYDLL.dll` の出力先（`bin\$(Configuration)\`）と揃えるためです。 |
| `SVBONY_DLL.vcxproj` の x64 構成にビルド後イベントを追加し、`SVBCameraSDK.dll` と `opencv_world460(d).dll` を出力フォルダへコピー | どちらも PATH 上に無いため、exe を直接実行すると `SVBONYDLL.dll` の依存解決に失敗していました。 |

修正後、Debug と Release の両方で exe が `Amd64` になること、出力フォルダから `SVBONYDLL.dll` をロードして `fnSVBONYDLL()` が 0 を返すことを確認しました。カメラ実機と望遠鏡での動作は未確認です。

---

## 2. 機能追加のレシピ

### 2.1 DLL に関数を追加して C# から呼ぶ

1. **`SVBONY_DLL/SVBONY_DLL.h`** の `extern "C" { ... }` ブロックにプロトタイプを追加します。
   ```cpp
   SVBONYDLL_API int setGamma(int g);
   ```
2. **`SVBONY_DLL/SVBONY_DLL.cpp`** に実装します。
   - 先頭で `if (!isOpen) return SVB_ERROR_CAMERA_CLOSED;` のようにオープン状態を確認します。
   - 例外は `try { ... } catch (...) { return SVB_ERROR_GENERAL_ERROR; }` で必ず DLL 内で止めます（C# 側に C++ 例外を出さない）。
   - 戻り値は `SVB_ERROR_CODE`（`include/SVBCameraSDK.h`）に合わせます。
3. **`SynScanControl/SvbonyDll.cs`** に宣言を追加します。
   ```csharp
   [DllImport("SVBONYDLL.dll")]
   public static extern int setGamma(int gamma);
   ```
4. 型の対応表（Windows x64）:

   | C++ | C# |
   |---|---|
   | `int` / `long` / `SVB_BOOL`（enum） | `int` |
   | `long long` | `long` |
   | `double` | `double` |
   | `unsigned char*`（バッファ） | `byte[]`（`[Out]`）または `IntPtr` |
   | `Struct*` | `ref Struct`（`[StructLayout(LayoutKind.Sequential)]`） |
   | `void` 戻り値 | `void`（`int` にしない） |

   C++ の `long` は 32bit です。C# の `long` と対応させないでください。

5. 構造体を拡張するときは、C++ と C# でフィールドの**順番・型・数**を完全に揃えます。末尾に追加すると安全です。

### 2.2 カメラのパラメータ（コントロール）を UI から変更する

既存の Gain と Exposure と同じパターンにします。SDK 呼び出しを撮影スレッドに集めて、`take()` と同時に SDK を呼ばないようにします。

1. `Settings.settings` にユーザー設定を追加します（下の 2.6 を参照）。
2. `FormMain.Designer.cs`（デザイナー）にコントロールを追加し、イベントで設定を保存して `isChangeSize = true;` にします。
3. `FormMain.Take_proc()` の `if (isChangeSize) { ... }` の中に、DLL の set 関数の呼び出しを追加します。
4. 取得値を表示したい場合は、`getParams` の構造体を拡張します（2.1 の 5 を参照）。

> 注: `isChangeSize` という名前ですが、実際には「パラメータ再適用フラグ」として使われています。毎回 ROI も再設定されます。

### 2.3 Detector（画像処理）を追加する

1. `SVBONY_DLL.cpp` に `void testXxx()` を追加します。入力は `color_img`（デベイヤー済み BGR）で、描画結果も `color_img` に書きます。前フレームが必要な場合は `color_img_old` を使います。
2. `take()` の `switch (detectorIndex)` に `case 9: testXxx(); break;` を追加します。
3. `FormMain.Designer.cs` の `comboBoxDetector.Items.AddRange` の**末尾**に表示名を追加します（index と case 番号を一致させるため）。
4. 処理は撮影スレッド上で 1 フレームごとに同期実行されます。重い処理はフレーム間隔（露出 + `Svbony_Interval_Add`）と UI の応答に直接影響します。

### 2.4 望遠鏡（ASCOM）操作を追加する

- `Ascom_util` の静的フィールド `T`（`ASCOM.DriverAccess.Telescope`）を使います。
- 新しいメソッドでは、まず `if (T == null || !T.Connected) return;` で接続を確認します。
- 例: GoTo は `T.SlewToCoordinatesAsync(ra, dec)`、追尾 ON/OFF は `T.Tracking = true`、移動速度は `T.AxisRates(TelescopeAxes.axisPrimary)` の範囲で `MoveAxis` の第 2 引数を指定します（現状は固定値 1）。
- 画面表示を更新するときは `FormMain.UpdateTelescopeInfo` に追記します。`timer2` から定期的に呼ばれます。

### 2.5 SatelliteTracker のボタンを追加する

1. `SatelliteTracker_util` にハンドル用の静的フィールドを追加します。
2. `FindTargetButton` で対象ボタンを特定します（子ウィンドウの数とタイトルで判別している）。
3. `Move` に `"XX"` と `"~XX"` の case を追加し、UI ボタンの `Tag` に `XX` を設定して `buttonSatellite_MouseDown/Up` に接続します。

SatelliteTracker の画面構成が変わると、ボタンの検出が壊れます。

### 2.6 設定値を追加する

- Visual Studio で `Properties/Settings.settings` を開いて追加すると、`Settings.Designer.cs` と `App.config` が自動更新されます。
- VS を使わずに編集する場合は、**3 ファイル**（`Settings.settings`、`Settings.Designer.cs`、`App.config`）をすべて手で揃えてください。
- 既存の `Gain` と `Exposure` は `string` 型で、使うときに `int.Parse` しています。新しい設定は `int` などの適切な型にしてください。

### 2.7 ガイドカメラのメーカーや機能を追加する（gc_* API）

[GUIDE_CAMERA.md](GUIDE_CAMERA.md) の「メーカーを追加するとき」を参照してください。C API を変えたら `GuideCameraApi.h` と `SynScanControl/GuideCameraDll.cs` の構造体を揃え、`tools/GuideCamTest` の `run SIM:0` と `stress SIM:0` で確認します。新しい .cpp は `/utf-8` 付き・プリコンパイル済みヘッダーなしでビルドします（日本語の文字列を UTF-8 で扱うため）。`GcWindow.cpp` は C++/WinRT を使うので、このファイルだけ C++17（`LanguageStandard` = `stdcpp17`）です。ウィンドウ取り込みは `windows` で ID を調べてから `run WIN:0x...`、SER は `run "SER:<パス>"` で確認します。

検出器（`GcDetect.cpp`）を変えたら、動画から切り出した SER で `detect "SER:<パス>" --mode point|extended --once 1 --play-speed 20 --csv <file>` を実行し、[ISS_DETECTOR.md](ISS_DETECTOR.md) §5 の検出率・処理時間と比べます。`GcDetectParams` に項目を足すときは `reserved` を減らして構造体の大きさを保ち、`GuideCameraDll.cs` と映像入力画面の設定画面（`DetectParamsView`）にも足します。

---

## 3. 動作確認のポイント

- **カメラ:** Start → `SV305` と `Histogram` の OpenCV ウィンドウが表示される → Gain、Exposure、Resolution、Detector の変更が次のフレームに反映される → Stop でウィンドウが閉じる。
- **望遠鏡:** SynScan Pro を起動 → SynScan ボタン → Chooser で SynScan Mobile を選ぶ → 座標表示が 0.5 秒ごとに更新される → 方向ボタンを押している間だけ動く。
- **SatelliteTracker:** アプリを起動し、Slewing パネルを表示した状態で SatelliteTracker ボタンを押す → ラベルにタイトルが表示される。
- デバッグ出力は `Debug.WriteLine` と DLL の `std::cout`／`printf` です。VS の出力ウィンドウで確認します（コンソールは無い）。

---

## 4. 改善候補（未着手）

優先度の高い順です。

1. `getParams` の `width_max`／`height_max` の修正と、エラーコードを正しく返すようにする。
2. `setDetector`／`whiteBalance` の C# 宣言を `void` にし、`setExposure` の引数を `int` にする。
3. 撮影を `Task.Result` 待ちから非同期化し、UI のブロックを解消する。
4. 撮影ループを専用スレッドに固定し、OpenCV ウィンドウのスレッドを一定にする（または画像を C# に渡して PictureBox に表示する）。
5. 画像の保存機能（FITS／PNG）。現状、画像は表示だけです。
