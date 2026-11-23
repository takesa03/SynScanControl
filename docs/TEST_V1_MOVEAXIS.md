# Phase 0 実機試験手順: SynScan Pro への MoveAxis（V-1〜V-6）

[PLAN_ISS_AUTOGUIDE.md](PLAN_ISS_AUTOGUIDE.md) の補正出力「案 C（`MoveAxis` を SynScan Pro に直接送る）」が使えるかを決めるための試験です。検証項目の定義は [RESEARCH_TRACKING_SYSTEM.md](RESEARCH_TRACKING_SYSTEM.md) 第 6 章にあります。

最重要は **V-1**（SatelliteTracker の衛星追尾中に、別クライアントから送った `MoveAxis` が重畳されるか）です。結果で案 C か案 A（SatelliteTracker のボタン操作）かが決まります。

---

## 1. 試験ツール SynScanProbe

場所: `tools/SynScanProbe/`（.NET 8 のコンソールアプリ。本体の `SynScanControl.sln` とは別にビルドする）

### 1.1 ビルドと起動

```powershell
Set-Location D:\Original\Claude\SynScanControl\tools\SynScanProbe
dotnet build -c Release
```

```powershell
.\bin\Release\net8.0\SynScanProbe.exe
```

- 既定の接続先は UDP `127.0.0.1:11881`（SynScan Pro と同じ PC）。別 PC なら `--host <IP>`。
- 送受信はすべて `logs\SynScanProbe_<日時>.csv` に記録されます（UTC と現地時刻、往復時間 ms）。**試験後はこの CSV を残してください。**
- 起動時に `ServerVersion` を送り、応答がなければ警告を出します。

### 1.2 主なコマンド

| コマンド | 内容 |
|---|---|
| `ver` / `radec` / `azalt` / `tracking` / `status` | `ServerVersion` / `RightAscensionDeclinationGet` / `AzimuthAltitudeGet` / `TrackingGet` / `TrackTrailPointsStatusGet` |
| `clock` | `SWMountClockGet` を送り、PC の UTC（送受信の中間時刻）と並べて表示（V-6） |
| `move <axis> <rate> [秒]` | `MoveAxis,<axis>,<rate>`。axis 0 = 主軸（Az/RA）、1 = 副軸（Alt/Dec）、rate は deg/s。指定秒後に自動で rate 0（既定 5 秒、0 で無効） |
| `pulse <axis> <rate> <ms>` | 位置取得 → `MoveAxis` → ms 後に rate 0 → 0.5 秒待って位置取得。指令上の移動量と実際の ΔAz/ΔAlt・ΔRA/ΔDec を表示 |
| `stop` | 両軸に `MoveAxis,<axis>,0` |
| `watch <cmd> <ms> [回数]` | 読み取りコマンドを周期実行（Enter で中止）。例 `watch azalt 200` |
| `note <text>` | ログにメモを残す（試験の区切りに使う） |
| `raw <text>` | 任意のコマンドを送る。読み取り系（`…Get`、`ServerVersion`）と `MoveAxis` のみ |
| `help` / `quit` | |

`--exec "ver;azalt;pulse 0 0.2 1000"` や `--script file.txt` で、決まった手順を自動実行できます。

### 1.3 安全機能

- `|rate|` の上限は 1.0 deg/s（`--max-rate` で変更）。超える指令は送りません。
- `move` は既定 5 秒で自動停止します。
- `quit`、Ctrl+C、Ctrl+Break、ウィンドウを閉じる、ログオフのときは、**このツールで動かした軸にだけ** rate 0 を送ります（Ok が返るまで最大 3 回）。動かしていない軸には何も送りません。rate 0 自体が衛星追尾を止めるかどうかも V-1 の確認対象だからです。
- GOTO などの動作制御コマンドは `raw` では送れません（`raw!` が必要。通常は使わない）。
- **非常時は SynScan Pro 側の停止ボタン、または架台の電源断を優先してください。** このツールの停止は UDP なので、届かない可能性があります。

### 1.4 中継モード（V-3、V-4 用）

SatelliteTracker と SynScan Pro の間に入り、全データグラムを時刻付きで記録します。内容は変更しません。

```powershell
.\bin\Release\net8.0\SynScanProbe.exe relay --listen 11882
```

SatelliteTracker の接続設定（「Connect to IP」、Remote Port / ServerPort 欄）を `127.0.0.1` / `11882` にして接続します。`MoveAxis` は軸ごとに「rate≠0 から rate 0 まで」の時間と、指令上の移動量（分角）を `集計` 行に出します。

- SatelliteTracker v0.25 は **TCP** で接続します（2026-11-23 の V-3 で確認）。その場合は TCP 中継を使います：`SynScanProbe.exe relay --tcp --port 11881`（127.0.0.1:11883 で受けて 127.0.0.1:11881 へ転送）。SatelliteTracker の Remote Port を `11883` にし、「Search devices when connecting」は外して「Connect to IP」を `127.0.0.1` にします。**11882 は SynScan App プロトコルではない**ので転送先にしないこと。中継は内容を変えず、rate の上限チェックもしません。
- **試験後は SatelliteTracker の接続先を 11881 に戻してください。**

---

## 2. 試験の前提と準備

- **日中に実施し、望遠鏡とガイド鏡にはキャップをする**（太陽を絶対に導入しない）。架台が自由に回転できるよう、ケーブルと周囲を確認する。
- SynScan Pro で架台に接続し、アライメント済み（または簡易アライメント）にする。USB 接続か Wi-Fi 接続かを記録する（V-5 に影響）。
- SatelliteTracker を SynScan Pro に接続し、試験走行（TestStartTime / カウントダウン）ができる状態にする。地平線から十分高いパスを選ぶ。
- PC の時刻同期状態を記録する:
  ```powershell
  w32tm /query /status
  ```
- SynScanProbe は 2 つ起動しておくと便利です（操作用と、`watch azalt 200` で位置を見続ける監視用）。UDP なので同時に使えます。

---

## 3. 試験手順

### V-1: 衛星追尾中の MoveAxis は重畳されるか

1. 監視用の SynScanProbe で `note V-1 準備` → `watch azalt 200` を開始する。
2. SatelliteTracker で試験走行を開始し、追尾が始まったら操作用で `status` を送る（追尾中の応答を記録）。
3. 追尾が安定したら、操作用で次を順に実行する。各手順の間は 10 秒以上あける。
   ```
   note V-1a rate0 only
   raw MoveAxis,1,0
   note V-1b pulse axis0
   pulse 0 0.2 2000
   note V-1c pulse axis1
   pulse 1 0.2 2000
   status
   ```
4. 監視側の Az/Alt の推移と SatelliteTracker の画面を見て、下の表のどれに当たるかを判定する。
5. 追尾が止まった場合は、SatelliteTracker を再開してから次へ進む。

| 判定 | 監視側の Az/Alt の推移 | 意味 |
|---|---|---|
| **重畳**（案 C 成立） | パルス中だけ追尾の動きに上乗せされ、パルス後は追尾の動きが続く（約 24 分角ずれたまま、または元の軌道に戻る） | 案 C で実装する。ずれたままか戻るかは V-4 で扱う |
| 置き換え | パルス中は追尾の動きが止まり rate 0.2 deg/s だけで動く。パルス後に追尾が再開する | 補正中に追尾が抜ける。案 C は条件付き（短いパルスなら可）。要検討 |
| 追尾停止 | パルス後、または `raw MoveAxis,1,0` の後に Az/Alt が動かなくなる | 案 C 不成立。案 A（ボタン操作）に切り替える |
| 拒否 | 応答が `Error` / `InvalidOperation` で、架台は動かない | 案 C 不成立。案 A |

`raw MoveAxis,1,0`（V-1a）で追尾が止まる場合は、rate 0 を送ること自体が危険です。案 C を採っても、本体では rate 0 の扱いを設計し直す必要があります。

### V-2: rate の単位、上限、分解能

衛星追尾はしない状態（SynScan Pro の追尾は恒星時またはオフ）で行います。追尾オフの方が差分が読みやすいです。

```
note V-2
pulse 0 0.01 3000
pulse 0 0.1 2000
pulse 0 0.5 2000
pulse 0 1.0 2000
pulse 1 0.1 2000
pulse 1 -0.1 2000
pulse 0 0.001 10000
```

- `指令上の移動量` と `ΔAz`/`ΔAlt` を比べ、rate が deg/s か、比が一定かを確認する（前後 0.5 秒の取得を含むので小さな差は出る）。
- 上限を調べるときは `--max-rate 4` などで起動し直し、`pulse 0 2.0 1000`、`pulse 0 3.0 1000` を試す。ISS のピーク角速度は 0.92 deg/s なので、補正用には 1 deg/s 程度まで使えれば十分。
- 最後の 0.001 deg/s（10 秒で 0.6 分角）で動くかどうかが分解能の目安。

### V-3: SatelliteTracker のオフセットボタンが送る rate

1. 中継モードを起動し、SatelliteTracker の接続先を `127.0.0.1:11882` にして接続する。
2. 追尾していない状態で、速度段階 0〜9 それぞれについて BtnD1p（主軸 +）を約 1 秒押して離す。D1n、D2p、D2n も一つの段階で確認する。
3. 中継のログの `MoveAxis,<axis>,<rate>` と `集計` 行から、段階 → rate（deg/s）の対応表を作る。
4. 押している間に `MoveAxis` が繰り返し送られるか（キーリピート相当）、押下時と離した時の 2 回だけかも記録する。

### V-4: オフセットは保持されるか

V-1 で「重畳」になった場合に行います。

1. 衛星追尾中に `pulse 0 0.2 2000`（約 24 分角）を送る。
2. 監視側の Az を、パルス前の追尾の延長と比べる。
   - パルス後もずれたまま → オフセットは位置として累積する（PI 制御の積分要素は不要か小さくてよい）。
   - 数秒で元の軌道に戻る → SatelliteTracker が軌道に引き戻している（常に補正を出し続ける必要がある）。
3. 中継モード経由で、SatelliteTracker のボタンを使った場合も同様に確認する（ボタンの場合の挙動と一致するか）。

### V-5: 指令から架台が動くまでの遅延

1. 監視用で `watch azalt 100` を実行しておく。
2. 操作用で `pulse 0 0.5 1000` を送る。
3. CSV で、`MoveAxis,0,0.5` の TX 時刻と、監視側で Az が変わり始めた RX 時刻の差を見る（100 ms 周期なので分解能は約 100 ms）。停止側（`MoveAxis,0,0` → Az が止まる）も同様に読む。
4. 運用は USB 接続のみ（Wi-Fi は使わない、2026-11-23 決定）なので、USB で測れば足りる。
5. より正確に測るには、ガイドカメラの映像（SharpCap のタイムスタンプ付き）で動き始めの時刻を読み、CSV の TX 時刻（UTC）と比べる。

`AzimuthAltitudeGet` の値は SynScan Pro が架台から読んだ位置なので、この方法には SynScan Pro の位置更新周期の遅れも含まれます。

### V-6: 時刻同期の精度

```
note V-6
clock
wait 1000
clock
wait 1000
clock
```

- 応答の書式は未確認です。応答文字列をそのまま記録し、PC UTC との差を読む。
- SatelliteTracker の `SyncSWMountClock` 実行前後で比べる。
- ISS の 100 ms の時刻ずれは約 5.5 分角の位置誤差になるので、差が 50 ms を超えるなら対策が必要です。

---

## 4. 結果記入欄

| ID | 結果 | 日付 / 接続方式 | ログ CSV |
|---|---|---|---|
| V-1 | **重畳（案 C 成立）。** 衛星追尾（試験走行）の最中に、別クライアントから `MoveAxis,1,0`（rate 0 だけ）、主軸 0.2 deg/s × 2 秒、副軸 0.2 deg/s × 2 秒を順に送った。応答はすべて `Ok,MoveAxis`。rate 0 では追尾の動きは変わらず（Alt 約 +0.062°/s、Az 約 −0.013°/s が続いた）。パルス中だけ追尾に上乗せされ（主軸 ΔAz 21.8 分角 / 指令 24 分角）、パルス後は同じ速さで追尾が続いた。SatelliteTracker にエラー表示なし | 2026-11-23 12:49 / USB | `SynScanProbe_20261123_124916.csv`、`…124928.csv`、`…124943.csv`、`…124955.csv`（監視 `…124723.csv`） |
| V-2 | **rate の単位は deg/s で、指令と実測の比は 1.00。** 追尾オフ、開始位置 Az 0.96°、Alt 14.16°。応答はすべて `Ok,MoveAxis`。指令 → 実測（分角）：主軸 0.01×3 s 1.80 → ΔAz 1.80、0.1×2 s 12.00 → 12.00、0.5×2 s 60.00 → 60.01、1.0×2 s 120.06 → 120.05、副軸 +0.1×2 s 12.00 → ΔAlt 12.01、−0.1×2 s −12.00 → −12.01、主軸 0.001×10 s 0.60 → 0.60。**分解能は 0.001 deg/s でも十分に動く。** 200 ms 監視では、1 deg/s でも動き出しと止まりがサンプル 1 つ（200 ms）以内で、加減速の傾斜は見えず、停止後の惰走もなかった。もう一方の軸への漏れは 0.0001°/s 以下。上限（1 deg/s 超）は未試験（ISS 補正には 1 deg/s で足りるため保留） | 2026-11-23 13:03 / USB | `SynScanProbe_20261123_130309.csv`、`…130323.csv`、`…130335.csv`、`…130348.csv`、`…130401.csv`、`…130413.csv`、`…130426.csv`（監視 `…130254.csv`） |
| V-3 | **完了。ボタンは押下時に rate、離した時に rate 0 の `MoveAxis` を送り、追尾に重畳する。** SatelliteTracker は **TCP** で接続する（UDP 中継には届かない）。SynScan App プロトコルの待ち受けは **TCP/UDP とも 11881**（SynScan Pro「Connect Settings」の「SynScan App protocol port (TCP/UDP)」）。11882 は別の「SynScan Communication Protocol」の口で、そこへ送った MoveAxis では架台は動かず、試験走行も `Conversation Timeout` になった（下記の 13:27 の記録）。`relay --tcp --port 11881`（11883 → 11881）にすると応答はすべて `Ok,…` で、試験走行（13:36:36 開始）中に段階 0〜3 の D1p、段階 3 の D1n・D2p・D2n（各 約 2 秒）を押した。200 ms 監視で、各パルス中だけ追尾の速さに rate が上乗せされ（段階 3：Az −0.035 → +0.031°/s、D1n −0.041 → −0.108°/s、D2p Alt +0.134 → +0.201°/s、D2n +0.150 → +0.087°/s）、離すと追尾の速さに戻った。D1p = 主軸 +、D1n = 主軸 −、D2p = 副軸 +、D2n = 副軸 −。11881 では最初の送信に応答が返り、再送はなかった。試験走行の開始時、SynScan Pro は架台を始点（Az 309.5°、Alt 0.27°）へ自動で導入した。追尾中も `TrackTrailPointsStatusGet` は 0 のまま。以下は 11882 で記録した段階ごとの値（rate の値は 11881 でも同じ）：BtnD1p の rate は恒星時（0.0041780746 deg/s）の倍数：段階 0 = 0.5×（0.0020890）、1 = 1×、2 = 8×（0.03342）、3 = 16×、4 = 32×、5 = 64×（0.2674）、6 = 128×（0.5348）、7 = 400×（1.671）、8 = 600×（2.507）、9 = 800×（3.342 deg/s）。押した時に rate、離した時に rate 0 を送るだけで、押している間の繰り返しはない。ただし段階 1 以降は、最初の送信に応答がなく、約 400 ms 後（`CommTimeoutMs` = 400）に同じ rate を再送している。TCP の応答は `Ok,MoveAxis` ではなく `#345DF400,30BF4500#` の形（2 つ目の値は 1 通ごとに 0x100 増える）。**追尾オフのこの試験では、架台は動かなかった**（ユーザーの目視、試験後の Az/Alt は V-2 終了時と同じ 4.2050°、14.1573°）。（11882 のとき）| 2026-11-23 13:27（11882）、13:38（11881、試験走行中）/ USB | `SynScanProbe_20261123_132322.csv`（11882）、`…133412.csv`（11881）、監視 `SynScanProbe_20261123_13*.csv`（V-3 tracking monitor） |
| V-4 | **オフセットは位置として保持・累積する（引き戻しなし）。** SatelliteTracker 試験走行中（11881 直結）に `pulse 0 0.2 2000`、`pulse 1 0.2 2000`、`pulse 0 -0.2 2000`、`pulse 1 -0.2 2000` を 30 秒間隔で送った。パルス前 12 秒の追尾を 2 次式で延長した軌道との差：主軸 + は +3/+8/+15 s 後に ΔAz +24.0/+24.0/+23.9 分角、副軸 + は ΔAlt +24.0/+24.0/+24.1、主軸 − は ΔAz −24.0/−24.1/−24.2、副軸 − は ΔAlt −23.9/−23.8/−23.3。もう一方の軸の差は 0.1 分角以下。25 s 後の差（最大 2 分角）は延長の誤差と見られる。指令量（24 分角）がそのまま残り、−側のパルスで元に戻った。V-3 のボタン操作（D1p/D1n、D2p/D2n）でも同様に追尾へ上乗せされた。V-1 の予備結果とも一致 | 2026-11-23 13:47 / USB | `SynScanProbe_20261123_1347*.csv`〜`1349*.csv`（pulse）、監視は V-4 monitor の CSV |
| V-5 | **遅延は約 10〜40 ms（USB）。** 追尾オフで `pulse 0 0.5 1000` を 3 回、監視 `watch azalt 100`。最初に Az が変わったサンプルの移動量を rate 0.5 deg/s で割って動き出し時刻を逆算すると、`MoveAxis,0,0.5` の TX から 39 ms、39 ms、8 ms。動いた量は 3 回とも 0.5003°（= 1001 ms 分）で、停止側の遅延も動き出しと同じ。指令 → 実測の比も 1.00（ΔAz 30.02 / 30.00 分角）。MoveAxis の往復は 0.2〜0.5 ms。`AzimuthAltitudeGet` は SynScan Pro が計算した位置なので、架台の実際の動き出しとはずれうる（より正確にはカメラ映像で確認） | 2026-11-23 13:51 / USB | pulse 3 本（13:51:34、13:51:45、13:51:57）、監視 V-5 monitor の CSV |
| V-6 | **架台時計は PC に十分そろうが、PC 時刻そのものが約 0.2 s ずれていた（50 ms の基準を超える）。** 13:55（SatelliteTracker の `SyncSWMountClock` は 13:35:33）に `clock` 3 回：応答は `Ok,SWMountClockGet,<Unix ms>`、架台時計 − PC UTC = **−17、−17、−17 ms**（往復 1 ms）。続けて `w32tm /stripchart /dataonly` で PC と NTP の差：time.windows.com −0.195〜−0.212 s、time.google.com −0.211〜−0.243 s、time.cloudflare.com −0.195〜−0.232 s（3 つのサーバーで一致。負の値は PC が進んでいる向きと見られる）。ntp.nict.jp は応答なし（0x800705B4）。PC の最後の同期は 12:03:18（約 1 時間 50 分前）、ルート分散 8.5 s。ISS では 0.2 s で約 11 分角の誤差になるので、**撮影直前に PC を NTP で再同期し、そのあと SatelliteTracker の Mount Clock「Set」で架台時計を合わせる**手順が必要。PC 時刻を常時正確に保つ方法（同期間隔の短縮や別の時刻同期ソフト）は未検討 | 2026-11-23 13:55 / USB | `clock` を送った CSV（13:55） |
| V-6（予備） | 予備の結果：NTP 同期（time.windows.com、階層 5）の後、`clock` 3 回で架台時計 − PC UTC = **+43 ms**（往復 1〜2 ms）。架台時計は SatelliteTracker が合わせたと見られる（同期前の 12:02 の値は 2858706 で、時刻ではなかった）。w32tm のルート分散は 8.5 s と大きく、PC 時刻そのものの確かさは別に確認が要る | 2026-11-23 12:58 / USB | `clock` を送った CSV（12:58） |

- 試験走行の注意：SatelliteTracker v0.25 は .NET Core 3.1 Desktop Runtime を前提にしている。この PC には 8.0 以降しかないため、`$env:DOTNET_ROLL_FORWARD = "Major"` を付けて起動した（2026-11-23、V-1 の範囲では問題なし）。

結果は [RESEARCH_TRACKING_SYSTEM.md](RESEARCH_TRACKING_SYSTEM.md) 第 6 章と計画書のリスク表にも反映します。

---

## 5. 未確認の前提（試験で分かったら書き換える）

- コマンドの末尾に改行は不要（公式文書の「枠組みなし」による）。応答がない場合は `--suffix cr` や `--suffix crlf` を試す。
- `MoveAxis` の応答は `Ok,MoveAxis` の形と想定している。往復時間は応答 2 番目のフィールド（コマンド名）で送信と対応付けて計算している。
- `SWMountClockGet` と `TrackTrailPointsStatusGet` の応答書式。
- SatelliteTracker と SynScan Pro の間が UDP であること（中継モードの前提）。
