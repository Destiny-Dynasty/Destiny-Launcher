// Native Inno controls: no additional runtime, web view or unsigned helper.
const
  UiCanvas = $16100D;
  UiPanel = $231B17;
  UiLine = $473C36;
  UiInk = $EBF4F9;
  UiMuted = $CAC2C0;
  UiGold = $50B7DF;
var
  UiBackground, UiLogo: TBitmapImage;
  UiSceneSource, UiScene: TBitmap;
  UiStatusText: String;
  UiStatusHeading: Boolean;
  UiPrimary, UiCustom, UiClose, UiMinimize: TBitmapButton;
  UiVersion, UiLanguage: TLabel;
  UiProgress, UiProgressMax: Integer;
  UiCustomForm: TSetupForm;
  UiDirectory: TNewEdit;
  UiDesktop: TNewCheckBox;
  UiSpace, UiValidation: TLabel;
  UiInstalling, UiFinished, UiDesktopSelected, UiCustomAccepted: Boolean;
  UiFraming: Boolean;
  UiNativeResize: TNotifyEvent;

function UiShowWindow(Handle: HWND; Command: Integer): Boolean;
  external 'ShowWindow@user32.dll stdcall';
function UiReleaseCapture: Boolean;
  external 'ReleaseCapture@user32.dll stdcall';
function UiSendMessage(Handle: HWND; Msg: LongWord; WParam, LParam: Longint): Longint;
  external 'SendMessageW@user32.dll stdcall';
function UiRoundRegion(X1, Y1, X2, Y2, Width, Height: Integer): THandle;
  external 'CreateRoundRectRgn@gdi32.dll stdcall';
function UiSetRegion(Handle: HWND; Region: THandle; Redraw: Boolean): Integer;
  external 'SetWindowRgn@user32.dll stdcall';
function UiWindowRect(Handle: HWND; var Bounds: TRect): Boolean;
  external 'GetWindowRect@user32.dll stdcall';
function UiStretchPixels(Dest: THandle; X, Y, Width, Height: Integer; Source: THandle;
  SourceX, SourceY, SourceWidth, SourceHeight: Integer; Operation: LongWord): Boolean;
  external 'StretchBlt@gdi32.dll stdcall';
function UiCopyPixels(Dest: THandle; X, Y, Width, Height: Integer; Source: THandle;
  SourceX, SourceY: Integer; Operation: LongWord): Boolean;
  external 'BitBlt@gdi32.dll stdcall';
function UiStretchMode(Canvas: THandle; Mode: Integer): Integer;
  external 'SetStretchBltMode@gdi32.dll stdcall';

#include "InstallerProgressSurface.iss"

procedure UiPrepareScene;
begin
  if (UiScene.Width = WizardForm.ClientWidth) and (UiScene.Height = WizardForm.ClientHeight) then exit;
  UiScene.Width := WizardForm.ClientWidth; UiScene.Height := WizardForm.ClientHeight;
  UiStretchMode(UiScene.Canvas.Handle, 4); // HALFTONE, scale the backdrop once.
  UiStretchPixels(UiScene.Canvas.Handle, 0, 0, UiScene.Width, UiScene.Height,
    UiSceneSource.Canvas.Handle, 0, 0, UiSceneSource.Width, UiSceneSource.Height, $00CC0020);
  UiBackground.Bitmap := UiScene;
end;

procedure UiSetStatus(Text: String);
begin
  UiStatusText := Text;
  UiRenderSurface;
end;

procedure UiFrame(Form: TSetupForm; Radius: Integer);
var
  Bounds: TRect;
begin
  // Regions use native window pixels. Compute them from the final HWND, rather
  // than retaining a region created before Inno's show-time size adjustment.
  if UiWindowRect(Form.Handle, Bounds) then
    UiSetRegion(Form.Handle, UiRoundRegion(0, 0, Bounds.Right - Bounds.Left + 1,
      Bounds.Bottom - Bounds.Top + 1, ScaleX(Radius), ScaleY(Radius)), True);
end;

procedure UiLayout(Sender: TObject);
begin
  if UiFraming then exit;
  UiFraming := True;
  try
    if UiNativeResize <> nil then UiNativeResize(Sender);
    if UiSurface = nil then exit;
    UiBackground.SetBounds(0, 0, WizardForm.ClientWidth, WizardForm.ClientHeight);
    UiPrepareScene;
    UiClose.Left := WizardForm.ClientWidth - ScaleX(52);
    UiMinimize.Left := WizardForm.ClientWidth - ScaleX(96);
    UiVersion.Top := WizardForm.ClientHeight - ScaleY(39);
    UiLanguage.Top := UiVersion.Top;
    UiLanguage.Left := WizardForm.ClientWidth - ScaleX(122);
    UiLayoutSurface;
    UiFrame(WizardForm, 20);
    Log(Format('Destiny UI: final client %dx%d; close right %d; language right %d', [WizardForm.ClientWidth, WizardForm.ClientHeight, UiClose.Left + UiClose.Width, UiLanguage.Left + UiLanguage.Width]));
  finally
    UiFraming := False;
  end;
end;

procedure UiCustomResize(Sender: TObject);
begin
  if UiFraming then exit;
  UiFraming := True;
  try UiFrame(UiCustomForm, 16);
  finally UiFraming := False; end;
end;

function UiLabel(Parent: TWinControl; Text: String; X, Y, W, H, Size: Integer; Color: TColor): TLabel;
begin
  Result := TLabel.Create(WizardForm);
  Result.Parent := Parent;
  Result.AutoSize := False;
  Result.Transparent := True;
  Result.SetBounds(ScaleX(X), ScaleY(Y), ScaleX(W), ScaleY(H));
  Result.Font.Name := 'Segoe UI'; Result.Font.Size := Size; Result.Font.Color := Color;
  Result.Caption := Text;
  Result.WordWrap := True;
end;

function UiBlend(A, B: TColor; Step, Count: Integer): TColor;
var I, Factor: Integer;
begin
  Result := 0; Factor := 1;
  for I := 0 to 2 do begin
    Result := Result + (((A mod 256) * (Count-Step) + (B mod 256)*Step) div Count)*Factor;
    A := A div 256; B := B div 256; Factor := Factor*256;
  end;
end;

procedure UiPaintButton(Button: TBitmapButton; Text: String; Primary: Boolean);
var
  C: TCanvas;
  W, H, I, Cut, Inset, Edge, Half, X, Y: Integer;
  Shade: TColor;
begin
  Button.Caption := Text;
  W := Button.Width - 4; H := Button.Height - 4;
  Button.Bitmap.Width := W; Button.Bitmap.Height := H;
  C := Button.Bitmap.Canvas;
  if (Button.Parent = WizardForm) and (UiScene.Width > 0) then
    UiCopyPixels(C.Handle, 0, 0, W, H, UiScene.Canvas.Handle, Button.Left+2, Button.Top+2, $00CC0020)
  else begin
    C.Brush.Color := UiPanel; C.Pen.Color := UiPanel;
    C.Rectangle(0,0,W,H);
  end;
  Cut := ScaleX(8); Inset := ScaleY(4); Half := H div 2;
  C.Brush.Style := bsClear;
  if Primary then begin
    for I := 0 to H-1 do begin
      Edge := Cut-I;
      if I >= Half then Edge := Cut-(H-1-I);
      if Edge < 0 then Edge := 0;
      if I < Half then Shade := UiBlend($7FD9EB,$50B7DF,I,Half)
      else Shade := UiBlend($50B7DF,$2595C8,I-Half,H-Half);
      if (I = 0) or (I = H-1) then Shade := $9FE9F8;
      C.Pen.Color := Shade; C.MoveTo(Edge,I); C.LineTo(W-Edge,I);
      if (I >= Inset) and (I < H-Inset) then begin
        X := Cut + Inset - I;
        if I >= Half then X := Cut + Inset - (H-1-I);
        if X < Inset then X := Inset;
        C.Pen.Color := $286E90;
        C.MoveTo(X,I);
        if (I = Inset) or (I = H-Inset-1) then C.LineTo(W-X,I)
        else begin C.LineTo(X+1,I); C.MoveTo(W-X-1,I); C.LineTo(W-X,I); end;
      end;
    end;
    C.Pen.Color := $246486;
    for I := -ScaleY(5) to ScaleY(5) do begin
      X := (ScaleY(5)-Round(Abs(I)))*4 div 5;
      Y := ScaleX(18);
      C.MoveTo(Y-X,Half+I); C.LineTo(Y+X+1,Half+I);
      C.MoveTo(W-Y-X,Half+I); C.LineTo(W-Y+X+1,Half+I);
    end;
    C.Font.Color := $0E1927;
  end else begin
    C.Brush.Style := bsSolid; C.Brush.Color := $262019;
    C.Pen.Color := $53483E; C.RoundRect(0,0,W,H,ScaleX(12),ScaleY(12));
    C.Brush.Style := bsClear; C.Font.Color := UiInk;
  end;
  C.Font.Name := 'Segoe UI'; C.Font.Height := -ScaleY(13);
  if Primary and (Button.Parent = WizardForm) then C.Font.Height := -ScaleY(16);
  C.Font.Style := [fsBold];
  C.TextOut((W-C.TextWidth(Text)) div 2,(H-C.TextHeight(Text)) div 2,Text);
end;

function UiButton(Parent: TWinControl; Text: String; X, Y, W, H: Integer; Primary: Boolean): TBitmapButton;
begin
  Result := TBitmapButton.Create(WizardForm);
  Result.Parent := Parent;
  Result.SetBounds(ScaleX(X), ScaleY(Y), ScaleX(W), ScaleY(H));
  Result.BackColor := clNone;
  Result.Cursor := crHand;
  Result.TabStop := True;
  UiPaintButton(Result, Text, Primary);
  // TBitmapButton subclasses BUTTON. Prevent Windows' default button painter
  // from drawing a light caption/background over our bitmap on state changes.
#ifndef UiAuditLegacyPaint
  UiSendMessage(Result.Handle, $00F4, $000B, 1); // BM_SETSTYLE, BS_OWNERDRAW
#endif
end;

type
  TUiMouseTrack = record
    Size, Flags: LongWord;
    Window: HWND;
    HoverTime: LongWord;
  end;
var
  UiHoverCallback: Longint;
  UiHotWindow: HWND;
function UiTrackLeave(var Track: TUiMouseTrack): Boolean;
  external 'TrackMouseEvent@user32.dll stdcall';

function UiHoverProc(Window: HWND; Msg: LongWord; WParam, LParam, Id, Data: Longint): Longint;
var
  Track: TUiMouseTrack;
  Button: TBitmapButton;
  Name: String;
begin
  if ((Msg = $0200) and (UiHotWindow <> Window)) or
     ((Msg = $02A3) or ((Msg = $000A) and (WParam = 0))) then begin
    if Data = 1 then begin Button := UiClose; Name := 'close'; end
    else begin Button := UiMinimize; Name := 'minimize'; end;
    if Msg = $0200 then begin
      Track.Size := 16; Track.Flags := 2; Track.Window := Window; Track.HoverTime := 0;
      if UiTrackLeave(Track) then begin
        UiHotWindow := Window;
        Name := Name + '-hot';
      end;
    end else if UiHotWindow = Window then UiHotWindow := 0;
    Button.PngImage.LoadFromFile(ExpandConstant('{tmp}\setup-') + Name + '.png');
  end;
  Result := UiDefaultSubclass(Window, Msg, WParam, LParam);
end;

procedure UiDetachWindowButtons;
begin
  if UiHoverCallback = 0 then exit;
  UiUnsubclass(UiClose.Handle, UiHoverCallback, 2);
  UiUnsubclass(UiMinimize.Handle, UiHoverCallback, 2);
end;

function UiWindowButton(Name, ImageFile: String; X: Integer): TBitmapButton;
begin
  Result := TBitmapButton.Create(WizardForm);
  Result.Parent := WizardForm;
  Result.SetBounds(ScaleX(X), ScaleY(8), ScaleX(44), ScaleY(38));
  Result.Caption := Name;
  Result.ShowHint := False;
  Result.BackColor := clNone;
  Result.ParentBackground := True;
  Result.Cursor := crHand; Result.TabStop := True;
  Result.PngImage.LoadFromFile(ExpandConstant('{tmp}\') + ImageFile);
  Result.Stretch := True;
#ifndef UiAuditLegacyPaint
  UiSendMessage(Result.Handle, $00F4, $000B, 1);
#endif
end;

procedure UiDrag(Sender: TObject);
begin
  UiReleaseCapture;
  UiSendMessage(WizardForm.Handle, $00A1, 2, 0);
end;

procedure UiCloseClick(Sender: TObject);
begin
  if WizardForm.CurPageID = wpInstalling then exit;
  if UiFinished then WizardForm.NextButton.OnClick(WizardForm.NextButton)
  else WizardForm.CancelButton.OnClick(WizardForm.CancelButton);
end;

procedure UiMinimizeClick(Sender: TObject);
begin
  UiShowWindow(WizardForm.Handle, 6);
end;

function UiExistingParent(Directory: String): String;
var
  Parent: String;
begin
  while (Length(Directory) > 3) and not DirExists(Directory) do begin
    Parent := ExtractFileDir(Directory);
    if Parent = Directory then break;
    Directory := Parent;
  end;
  Result := Directory;
end;

procedure UiSpaceChanged(Sender: TObject);
var
  Directory: String;
  FreeMB, TotalMB: Cardinal;
begin
  Directory := UiExistingParent(Trim(UiDirectory.Text));
  if GetSpaceOnDisk(Directory, True, FreeMB, TotalMB) then
    UiSpace.Caption := 'Espacio necesario: {#RequiredMB} MB   |   Disponible: ' + IntToStr(FreeMB div 1024) + ' GB'
  else UiSpace.Caption := 'Espacio necesario: {#RequiredMB} MB';
  UiValidation.Caption := '';
end;

procedure UiBrowseClick(Sender: TObject);
var
  Directory: String;
begin
  Directory := UiDirectory.Text;
  if BrowseForFolder('Carpeta de Destiny Launcher', Directory, True) then UiDirectory.Text := Directory;
end;

procedure UiCustomCancel(Sender: TObject);
begin
  UiCustomForm.Close();
end;

procedure UiDesktopToggle(Sender: TObject);
begin
  UiDesktop.Checked := not UiDesktop.Checked;
end;

procedure UiCustomKey(Sender: TObject; var Key: Word; Shift: TShiftState);
begin
  if Key = 27 then begin
    UiCustomForm.Close();
    Key := 0;
  end;
end;

function UiValidDirectory(Directory: String): Boolean;
var
  FreeMB, TotalMB: Cardinal;
  Existing: String;
begin
  Result := False;
  Directory := Trim(Directory);
  if (Length(Directory) <= 3) or not ((Copy(Directory, 2, 2) = ':\') or (Copy(Directory, 1, 2) = '\\')) or (Pos('"', Directory) > 0) then begin
    UiValidation.Caption := 'Selecciona una carpeta de instalación válida.';
    exit;
  end;
  Existing := UiExistingParent(Directory);
  if GetSpaceOnDisk(Existing, True, FreeMB, TotalMB) and (FreeMB < {#RequiredMB}) then begin
    UiValidation.Caption := 'No hay espacio suficiente en esta unidad.';
    exit;
  end;
  Result := True;
end;

procedure UiCustomAccept(Sender: TObject);
begin
  if not UiValidDirectory(UiDirectory.Text) then exit;
  WizardForm.DirEdit.Text := Trim(UiDirectory.Text);
  UiDesktopSelected := UiDesktop.Checked;
  UiCustomAccepted := True;
  UiCustomForm.Close();
end;

procedure UiPrimaryClick(Sender: TObject);
var
  Code: Integer;
begin
  if UiFinished then begin
    if not Exec(ExpandConstant('{app}\DestinyLauncher.exe'), '', ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, Code) then begin
      UiStatusHeading := False;
      UiSetStatus('No se pudo abrir el launcher. Puedes iniciarlo desde Inicio.');
      exit;
    end;
  end else if UiDesktopSelected then WizardSelectTasks('desktopicon')
  else WizardSelectTasks('!desktopicon');
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

#ifdef InstallerUiAudit
  #include "InstallerUiAudit.iss"
#endif

procedure UiCustomClick(Sender: TObject);
var
  Browse, AcceptButton, BackButton: TBitmapButton;
  DirectoryLabel: TLabel;
  DesktopLabel: TLabel;
begin
  UiCustomAccepted := False;
  UiCustomForm := CreateCustomForm();
  try
    UiCustomForm.Caption := 'Instalación personalizada';
    UiCustomForm.BorderStyle := bsNone;
    UiCustomForm.KeyPreview := True; UiCustomForm.OnKeyDown := @UiCustomKey;
    UiCustomForm.Color := UiPanel;
    UiCustomForm.ClientWidth := ScaleX(624); UiCustomForm.ClientHeight := ScaleY(344);
    UiCustomForm.Position := poMainFormCenter;
    UiLabel(UiCustomForm, 'DESTINY   /   INSTALACIÓN', 28, 22, 560, 18, 8, UiGold).Font.Style := [fsBold];
    UiLabel(UiCustomForm, 'Instalación personalizada', 28, 45, 560, 38, 19, UiInk).Font.Name := 'Georgia';
    DirectoryLabel := UiLabel(UiCustomForm, 'CARPETA DEL LAUNCHER', 28, 100, 560, 20, 8, UiMuted);
    UiDirectory := TNewEdit.Create(UiCustomForm);
    UiDirectory.Parent := UiCustomForm;
    UiDirectory.SetBounds(ScaleX(28), ScaleY(129), ScaleX(452), ScaleY(32));
    UiDirectory.Font.Name := 'Segoe UI'; UiDirectory.Font.Size := 10;
    UiDirectory.Color := UiCanvas; UiDirectory.Font.Color := UiInk;
    UiDirectory.Text := WizardForm.DirEdit.Text;
    UiDirectory.SelStart := 0;
    DirectoryLabel.FocusControl := UiDirectory;
    UiDirectory.OnChange := @UiSpaceChanged;
    Browse := UiButton(UiCustomForm, 'Cambiar', 490, 125, 106, 40, False);
    Browse.OnClick := @UiBrowseClick;
    UiSpace := UiLabel(UiCustomForm, '', 28, 174, 568, 24, 9, UiMuted);
    UiDesktop := TNewCheckBox.Create(UiCustomForm);
    UiDesktop.Parent := UiCustomForm;
    UiDesktop.SetBounds(ScaleX(28), ScaleY(204), ScaleX(22), ScaleY(26));
    UiDesktop.Font.Name := 'Segoe UI'; UiDesktop.Font.Size := 10;
    UiDesktop.Font.Color := UiInk; UiDesktop.Color := UiPanel;
    UiDesktop.Caption := ' '; UiDesktop.Checked := UiDesktopSelected;
    // Associate the full label with the compact native checkbox.
    DesktopLabel := UiLabel(UiCustomForm, 'Acceso directo en el escritorio', 56, 207, 540, 24, 10, UiInk);
    DesktopLabel.Cursor := crHand; DesktopLabel.FocusControl := UiDesktop;
    DesktopLabel.OnClick := @UiDesktopToggle;
    UiValidation := UiLabel(UiCustomForm, '', 28, 235, 568, 24, 9, $96A3E0);
    BackButton := UiButton(UiCustomForm, 'Volver', 28, 275, 110, 42, False);
    BackButton.OnClick := @UiCustomCancel;
    AcceptButton := UiButton(UiCustomForm, 'Continuar e instalar', 378, 275, 218, 42, True);
    AcceptButton.OnClick := @UiCustomAccept;
    BackButton.TabOrder := 0;
    UiCustomForm.ActiveControl := BackButton;
    UiSpaceChanged(nil);
    UiCustomForm.KeepSizeY := True;
    UiCustomForm.FlipSizeAndCenterIfNeeded(True, WizardForm, False);
    UiCustomForm.OnResize := @UiCustomResize;
    UiCustomResize(UiCustomForm);
    UiCustomForm.ShowModal();
  finally
    UiCustomForm.Free();
  end;
  if UiCustomAccepted then UiPrimaryClick(nil);
end;

procedure InitializeWizard;
var
  I: Integer;
begin
  if WizardSilent then exit;
  WizardForm.BorderStyle := bsNone;
  WizardForm.Color := UiCanvas;
  WizardForm.ClientWidth := ScaleX(840); WizardForm.ClientHeight := ScaleY(520);
  WizardForm.Position := poScreenCenter;
  for I := 0 to WizardForm.ControlCount - 1 do WizardForm.Controls[I].Visible := False;
  ExtractTemporaryFile('setup-background.png'); ExtractTemporaryFile('setup-logo.png');
  ExtractTemporaryFile('setup-close.png'); ExtractTemporaryFile('setup-minimize.png');
  ExtractTemporaryFile('setup-close-hot.png'); ExtractTemporaryFile('setup-minimize-hot.png');
  UiBackground := TBitmapImage.Create(WizardForm);
  UiBackground.Parent := WizardForm;
  UiBackground.SetBounds(0, 0, ScaleX(840), ScaleY(520));
  UiBackground.PngImage.LoadFromFile(ExpandConstant('{tmp}\setup-background.png'));
  UiSceneSource := TBitmap.Create; UiSceneSource.Assign(UiBackground.Bitmap);
  UiScene := TBitmap.Create;
  UiBackground.Stretch := False; UiBackground.OnClick := @UiDrag;
  UiLogo := TBitmapImage.Create(WizardForm);
  UiLogo.Parent := WizardForm; UiLogo.BackColor := clNone;
  UiLogo.PngImage.LoadFromFile(ExpandConstant('{tmp}\setup-logo.png'));
  UiLogo.SetBounds(ScaleX(82), ScaleY(68), ScaleX(246), ScaleY(188));
  UiLogo.Stretch := True;
  UiPrimary := UiButton(WizardForm, 'Instalación rápida', 64, 294, 282, 58, True);
  UiPrimary.OnClick := @UiPrimaryClick;
  UiCustom := UiButton(WizardForm, 'Instalación personalizada', 64, 360, 282, 46, False);
  UiCustom.OnClick := @UiCustomClick;
  UiVersion := UiLabel(WizardForm, 'DESTINY LAUNCHER  /  {#AppVersion}', 32, 481, 550, 22, 8, UiMuted);
  UiLanguage := UiLabel(WizardForm, 'Español', 718, 481, 90, 22, 9, UiMuted); UiLanguage.Alignment := taRightJustify;
  UiClose := UiWindowButton('Cerrar instalador', 'setup-close.png', 788); UiClose.OnClick := @UiCloseClick;
  UiMinimize := UiWindowButton('Minimizar', 'setup-minimize.png', 744); UiMinimize.OnClick := @UiMinimizeClick;
  UiHoverCallback := CreateCallback(@UiHoverProc);
  UiSubclass(UiClose.Handle, UiHoverCallback, 2, 1);
  UiSubclass(UiMinimize.Handle, UiHoverCallback, 2, 2);
  UiCreateSurface;
  WizardForm.KeepSizeY := True;
  WizardForm.FlipSizeAndCenterIfNeeded(False, nil, False);
  UiNativeResize := WizardForm.OnResize;
  WizardForm.OnResize := @UiLayout;
  UiLayout(WizardForm);
  UiPaintButton(UiPrimary, UiPrimary.Caption, True);
  UiPaintButton(UiCustom, UiCustom.Caption, False);
  WizardForm.Repaint;
#ifdef InstallerUiAudit
  UiAuditStart;
#endif
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = wpSelectDir) or (PageID = wpSelectProgramGroup) or (PageID = wpSelectTasks) or (PageID = wpReady);
end;

procedure CurPageChanged(PageID: Integer);
begin
  if WizardSilent then exit;
  UiLayout(WizardForm);
  // Inno changes button visibility when navigating; keep its chrome suppressed.
  WizardForm.NextButton.SetBounds(-ScaleX(400), 0, ScaleX(100), ScaleY(30));
  WizardForm.NextButton.TabStop := False;
  WizardForm.NextButton.Visible := PageID <> wpInstalling;
  WizardForm.BackButton.Visible := False;
  // Inno's close path checks CancelButton.CanFocus, even for Alt+F4. Keep
  // this native command alive outside the client area instead of hiding it.
  WizardForm.CancelButton.SetBounds(-ScaleX(200), 0, ScaleX(100), ScaleY(30));
  WizardForm.CancelButton.TabStop := False;
  WizardForm.CancelButton.Visible := True;
  WizardForm.OuterNotebook.Visible := False;
  WizardForm.MainPanel.Visible := False; WizardForm.Bevel.Visible := False;
  UiInstalling := (PageID = wpPreparing) or (PageID = wpInstalling);
  UiFinished := PageID = wpFinished;
  UiClose.Enabled := PageID <> wpInstalling;
  UiPrimary.Visible := not UiInstalling;
  UiCustom.Visible := not UiInstalling and not UiFinished;
  UiPrimary.Top := ScaleY(294);
  UiStatusHeading := False;
  UiSurface.Visible := False;
  if not UiInstalling and not UiFinished then WizardForm.Repaint;
  if UiInstalling then begin
    UiLayoutSurface;
    UiSetStatus('Preparando instalación…');
    UiSurface.Visible := True;
  end;
  if UiFinished then begin
    UiStatusHeading := True;
    UiLayoutSurface;
    UiSetStatus('Instalación completada');
    UiSurface.Visible := True;
    UiPrimary.Top := ScaleY(344);
    UiPaintButton(UiPrimary, 'Abrir launcher', True);
    WizardForm.Repaint;
#ifdef InstallerUiAudit
    UiAuditFinished;
#endif
  end;
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  if WizardSilent or (MaxProgress <= 0) then exit;
  UiProgress := CurProgress; UiProgressMax := MaxProgress;
  UiSetStatus('Instalando  ' + IntToStr(Round(100.0 * CurProgress / MaxProgress)) + '%');
#ifdef InstallerUiAudit
  UiAuditProgress(CurProgress, MaxProgress);
#endif
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  Cancel := CurPageID <> wpInstalling;
  Confirm := False;
end;




