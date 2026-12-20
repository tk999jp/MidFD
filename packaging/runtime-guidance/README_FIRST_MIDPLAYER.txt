======================================================================
MidPlayerを起動する前に (README FIRST)
======================================================================

MidPlayerはMidFDとは別に起動するWindows x64アプリです。
起動には.NET 10.0 Desktop Runtime (Windows x64)が必要です。

このZIPにはMidPlayer本体、Standalone用音声／MIDI機能、
MidFDと同じ画像・動画Viewer、SusieHost32／64が含まれます。
動画再生はWindows Media Foundationを使用します。

MidPlayer.exeを起動すると、同じ画面で次のfileを開けます。

- 画像／動画
- WAV、MP3、FLAC、AAC／M4Aなどの対応音声
- MIDI／KAR
- CUE sheetで参照される音声file

「開く」から複数fileを選択できます。複数fileのdrag-and-drop、
command line引数、WindowsのSendToから渡されたfileはPlaylistへ追加されます。

音声出力はWASAPIを使用します。利用できる出力device、codec、
Windows音源、音声file形式は環境により異なります。
再生できないfileや利用できないdeviceは画面にエラーを表示します。

MIDIは利用可能なMicrosoft GS Wavetable Synth等のMIDI output、
ユーザーが指定したSF2、または対応範囲を限定したSFZを使用できます。
SoundFont／SFZ sampleは同梱していません。

======================================================================
