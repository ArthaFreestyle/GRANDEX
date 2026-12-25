; Installer GRANDEX. Jangan dikompilasi langsung; pakai rilis\buat.ps1, yang menyiapkan isinya lebih dulu.
; Satu berkas untuk Windows 32-bit dan 64-bit; yang cocok dipilih sendiri saat dipasang.

#ifndef Versi
  #error Jalankan lewat rilis\buat.ps1
#endif

[Setup]
; Jangan diubah: dengan id inilah versi baru dikenali sebagai pembaruan, bukan aplikasi lain.
AppId={{6E0B7C52-3B0F-4F0E-9C39-5D1B7A4E2F61}
AppName=GRANDEX
AppVersion={#Versi}
AppVerName=GRANDEX {#Versi}
AppPublisher=GRANDEX
VersionInfoVersion={#Versi}
; Windows 7 SP1, batas terendah .NET 6.
MinVersion=6.1sp1
; Di Program Files, supaya alamat server hanya bisa diubah administrator.
PrivilegesRequired=admin
DefaultDirName={autopf}\GRANDEX
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#Keluaran}
OutputBaseFilename=GRANDEX-{#Versi}-setup
SetupIconFile=..\Assets\Logo\grand.ico
UninstallDisplayIcon={app}\GRANDEX.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

[Languages]
; Default.isl mengisi pesan yang belum ada di terjemahannya.
Name: "id"; MessagesFile: "compiler:Default.isl,Indonesian.isl"

[Files]
; appsettings.json ditulis di bawah dari isian alamat server, jadi pembaruan tidak menimpanya.
Source: "{#Isi}\win-x64\*"; DestDir: "{app}"; Excludes: "appsettings.json,*.pdb"; Flags: ignoreversion recursesubdirs; Check: Is64BitInstallMode
Source: "{#Isi}\win-x86\*"; DestDir: "{app}"; Excludes: "appsettings.json,*.pdb"; Flags: ignoreversion recursesubdirs; Check: not Is64BitInstallMode

[InstallDelete]
; Berkas milik versi lama yang sudah tidak dipakai versi baru.
Type: files; Name: "{app}\*.dll"

[Icons]
Name: "{autoprograms}\GRANDEX"; Filename: "{app}\GRANDEX.exe"
Name: "{autodesktop}\GRANDEX"; Filename: "{app}\GRANDEX.exe"

[Run]
Filename: "{app}\GRANDEX.exe"; Description: "Buka GRANDEX sekarang"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\appsettings.json"

[Code]
var
  HalamanServer: TInputQueryWizardPage;

function GetModuleHandle(Nama: String): THandle; external 'GetModuleHandleW@kernel32.dll stdcall';
function GetProcAddress(Modul: THandle; Nama: AnsiString): Longword; external 'GetProcAddress@kernel32.dll stdcall';

{ ---------- Prasyarat Windows 7 dan 8.1 ---------- }

function InitializeSetup: Boolean;
var
  Kurang: String;
begin
  Kurang := '';
  { KB3063858 menambahkan fungsi ini ke Windows 7; Windows yang lebih baru sudah punya. }
  if GetProcAddress(GetModuleHandle('kernel32.dll'), 'SetDefaultDllDirectories') = 0 then
    Kurang := Kurang + #13#10 + '- Pembaruan Windows KB3063858';
  { Bawaan sejak Windows 10; di bawahnya dipasang oleh Visual C++ Redistributable. }
  if not FileExists(ExpandConstant('{sys}\ucrtbase.dll')) then
    Kurang := Kurang + #13#10 + '- Microsoft Visual C++ 2015-2019 Redistributable';

  Result := True;
  if Kurang <> '' then
    Result := SuppressibleMsgBox(
      'Komputer ini belum punya:' + #13#10 + Kurang + #13#10#13#10 +
      'Tanpa itu GRANDEX tidak bisa dibuka. Tetap pasang sekarang?',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDYES) = IDYES;
end;

{ ---------- Alamat server ---------- }

{ Alamat dari pemasangan sebelumnya; kosong kalau belum ada. }
function AlamatTersimpan: String;
var
  Baris: TArrayOfString;
  Teks: String;
  I, P: Integer;
begin
  Result := '';
  if not LoadStringsFromFile(AddBackslash(WizardDirValue) + 'appsettings.json', Baris) then Exit;
  for I := 0 to GetArrayLength(Baris) - 1 do
  begin
    P := Pos('"BaseUrl"', Baris[I]);
    if P = 0 then Continue;
    Teks := Copy(Baris[I], P + Length('"BaseUrl"'), Length(Baris[I]));
    P := Pos('"', Teks);
    if P = 0 then Exit;
    Teks := Copy(Teks, P + 1, Length(Teks));
    P := Pos('"', Teks);
    if P > 0 then Result := Copy(Teks, 1, P - 1);
    Exit;
  end;
end;

procedure InitializeWizard;
var
  Alamat: String;
begin
  HalamanServer := CreateInputQueryPage(wpWelcome, 'Alamat server',
    'Server tempat GRANDEX mengambil barang dan menyimpan nota.',
    'Tanyakan ke admin kalau belum tahu. Contoh: http://192.168.1.10:3000');
  HalamanServer.Add('Alamat server:', False);

  { /SERVER=... untuk pemasangan tanpa layar; kalau tidak ada, pakai alamat yang lama. }
  Alamat := ExpandConstant('{param:SERVER}');
  if Alamat = '' then Alamat := AlamatTersimpan;
  if Alamat = '' then Alamat := 'http://';
  HalamanServer.Values[0] := Alamat;
end;

function Rapikan(Alamat: String): String;
begin
  Result := Trim(Alamat);
  while (Length(Result) > 0) and (Result[Length(Result)] = '/') do
    Delete(Result, Length(Result), 1);
end;

{ Hanya http(s)://nama[:port]. Isinya juga masuk ke JSON, jadi tanda lain ditolak. }
function AlamatSah(Alamat: String): Boolean;
var
  Sisa, Port: String;
  I, P: Integer;
begin
  Result := False;
  if Pos('http://', Lowercase(Alamat)) = 1 then Sisa := Copy(Alamat, 8, Length(Alamat))
  else if Pos('https://', Lowercase(Alamat)) = 1 then Sisa := Copy(Alamat, 9, Length(Alamat))
  else Exit;

  P := Pos(':', Sisa);
  if P > 0 then
  begin
    Port := Copy(Sisa, P + 1, Length(Sisa));
    Sisa := Copy(Sisa, 1, P - 1);
    if (Length(Port) > 5) or (StrToIntDef(Port, 0) < 1) or (StrToIntDef(Port, 0) > 65535) then Exit;
    for I := 1 to Length(Port) do
      if (Port[I] < '0') or (Port[I] > '9') then Exit;
  end;
  if Sisa = '' then Exit;
  for I := 1 to Length(Sisa) do
    if Pos(Lowercase(Sisa[I]), 'abcdefghijklmnopqrstuvwxyz0123456789.-_') = 0 then Exit;
  Result := True;
end;

function ServerMenjawab(Alamat: String): Boolean;
var
  Http: Variant;
begin
  Result := False;
  try
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.SetTimeouts(5000, 5000, 5000, 5000);
    Http.Open('GET', Alamat + '/health', False);
    Http.Send('');
    Result := Http.Status = 200;
  except
    Log('Server tidak menjawab: ' + GetExceptionMessage);
  end;
end;

function NextButtonClick(IdHalaman: Integer): Boolean;
var
  Alamat: String;
begin
  Result := True;
  if IdHalaman <> HalamanServer.ID then Exit;

  Alamat := Rapikan(HalamanServer.Values[0]);
  HalamanServer.Values[0] := Alamat;
  if not AlamatSah(Alamat) then
  begin
    SuppressibleMsgBox('Alamat server belum benar. Contoh: http://192.168.1.10:3000', mbError, MB_OK, IDOK);
    Result := False;
    Exit;
  end;

  WizardForm.NextButton.Enabled := False;
  try
    Result := ServerMenjawab(Alamat);
  finally
    WizardForm.NextButton.Enabled := True;
  end;
  if not Result then
    Result := SuppressibleMsgBox(
      'Server di ' + Alamat + ' tidak menjawab. Mungkin alamatnya keliru, atau servernya sedang mati.' + #13#10#13#10 +
      'Tetap pakai alamat ini?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDYES) = IDYES;
end;

function UpdateReadyMemo(Spasi, BarisBaru, InfoUser, InfoFolder, InfoTipe, InfoKomponen, InfoGrup, InfoTugas: String): String;
begin
  Result := 'Alamat server:' + BarisBaru + Spasi + HalamanServer.Values[0];
end;

procedure CurStepChanged(Langkah: TSetupStep);
var
  Isi: TArrayOfString;
begin
  if Langkah <> ssPostInstall then Exit;
  SetArrayLength(Isi, 5);
  Isi[0] := '{';
  Isi[1] := '  "Api": {';
  Isi[2] := '    "BaseUrl": "' + HalamanServer.Values[0] + '"';
  Isi[3] := '  }';
  Isi[4] := '}';
  if not SaveStringsToUTF8FileWithoutBOM(ExpandConstant('{app}\appsettings.json'), Isi, False) then
    RaiseException('Alamat server gagal disimpan ke ' + ExpandConstant('{app}\appsettings.json'));
end;
