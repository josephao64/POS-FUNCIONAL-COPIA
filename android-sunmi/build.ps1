$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:JAVA_HOME = 'C:\Program Files\Java\jdk-17'
$jdk = "$env:JAVA_HOME/bin"
Set-Location "$PSScriptRoot/../output/sunmi-build"
$bt = './android-15'
$api = './android-35/android.jar'
New-Item -ItemType Directory -Force classes | Out-Null
& "$jdk/javac.exe" --release 8 -encoding UTF-8 -classpath "$api;lib/classes.jar" -d classes "$PSScriptRoot/MainActivity.java"
& "$jdk/jar.exe" cf app.jar -C classes .
& "$jdk/java.exe" -cp "$bt/lib/d8.jar" com.android.tools.r8.D8 --min-api 23 --lib $api app.jar lib/classes.jar
& "$bt/aapt2.exe" link -I $api --manifest "$PSScriptRoot/AndroidManifest.xml" -o base.apk
& "$jdk/jar.exe" uf base.apk classes.dex
& "$bt/zipalign.exe" -f 4 base.apk aligned.apk
$key = "$env:USERPROFILE/.android/sistemi-local.p12"
if (!(Test-Path $key)) {
  New-Item -ItemType Directory -Force "$env:USERPROFILE/.android" | Out-Null
  $env:SIGN_PASS = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
  ConvertTo-SecureString $env:SIGN_PASS -AsPlainText -Force | ConvertFrom-SecureString | Set-Content "$key.dpapi"
  & "$jdk/keytool.exe" -genkeypair -keystore $key -storepass:env SIGN_PASS -alias sistemi -keyalg RSA -keysize 3072 -validity 9000 -dname 'CN=Sistemi POS Local'
} else {
  $env:SIGN_PASS = [Net.NetworkCredential]::new('',(Get-Content "$key.dpapi" | ConvertTo-SecureString)).Password
}
& "$jdk/java.exe" -jar "$bt/lib/apksigner.jar" sign --ks $key --ks-pass env:SIGN_PASS --out ../SISTEMI-Android.apk aligned.apk
& "$jdk/java.exe" -jar "$bt/lib/apksigner.jar" verify --verbose ../SISTEMI-Android.apk
