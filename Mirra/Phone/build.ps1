param([string]$OutputDirectory = "$PSScriptRoot\..\..\dist")
$ErrorActionPreference = "Stop"
$OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
Set-Location $PSScriptRoot
$sdk = $env:ANDROID_HOME
if (!$sdk) { $sdk = "$env:LOCALAPPDATA\Android\Sdk" }
$tools = "$sdk\build-tools\36.0.0"
$android = "$sdk\platforms\android-36\android.jar"
$out = "$PSScriptRoot\..\build\phone"
$keys = "$env:LOCALAPPDATA\Mirra\Signing"
$apk = Join-Path $OutputDirectory "Mirra-USB.apk"
New-Item -ItemType Directory -Force "$out\classes","$out\gen",$keys,$OutputDirectory | Out-Null
function Invoke-BuildTool($file) {
    & $file @args
    if ($LASTEXITCODE -ne 0) { throw "$file failed with exit code $LASTEXITCODE" }
}

Invoke-BuildTool "$tools\aapt2.exe" compile --dir res -o "$out\res.zip"
Invoke-BuildTool "$tools\aapt2.exe" link -o "$out\base.apk" -I $android --manifest AndroidManifest.xml --java "$out\gen" "$out\res.zip"
Invoke-BuildTool javac -encoding UTF-8 -source 8 -target 8 -bootclasspath "$android;$tools\core-lambda-stubs.jar" -d "$out\classes" Main.java Monitor.java Boot.java Cast.java ViewerTls.java Discovery.java Pairing.java Rescue.java RescueStop.java RescueProtocol.java "$out\gen\io\mirra\usb\R.java"
Invoke-BuildTool jar cf "$out\code.jar" -C "$out\classes" .
Invoke-BuildTool "$tools\d8.bat" --min-api 29 --lib $android --output $out "$out\code.jar"
Invoke-BuildTool jar uf "$out\base.apk" -C $out classes.dex
Invoke-BuildTool "$tools\zipalign.exe" "-f" 4 "$out\base.apk" "$out\aligned.apk"

# Private per-user signing key. Keep the keystore and password out of the app folder.
if (!(Test-Path "$keys\mirra.p12")) {
    [IO.File]::WriteAllText("$keys\password.txt", [Guid]::NewGuid().ToString("N"))
    Invoke-BuildTool keytool -genkeypair -keystore "$keys\mirra.p12" -storetype PKCS12 "-storepass:file" "$keys\password.txt" -alias mirra -keyalg RSA -keysize 3072 -validity 10000 -dname "CN=Mirra USB Local"
}
Invoke-BuildTool "$tools\apksigner.bat" sign --ks "$keys\mirra.p12" --ks-pass "file:$keys\password.txt" --v4-signing-enabled false --out $apk "$out\aligned.apk"
Invoke-BuildTool "$tools\apksigner.bat" verify --verbose $apk



