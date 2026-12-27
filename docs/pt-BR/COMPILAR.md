# Compilar e instalar

[English](../BUILDING.md)

## O que é preciso
- Windows 10 ou mais novo, com Visual Studio 2017 ou 2019 (ou o Build Tools) e a carga de trabalho
  **Plataforma Universal do Windows**.
- Um SDK do Windows 10. O projeto pede o 15063; outro é escolhido com `TargetPlatformVersion`, como abaixo. Esta
  versão foi compilada com o 16299.
- Opcional: o pacote de direcionamento do .NET Framework 4.5, para compilar o pequeno auxiliar do Discord usado no PC.
  Sem ele, mantenha `SkipDiscordBridge=true` como abaixo, e o auxiliar que já vem no código é usado.
- Internet na primeira compilação (NuGet: `Microsoft.NETCore.UniversalWindowsPlatform` 5.1.0, `Win2D.uwp` 1.21.0).

O código é **C# 6**, porque o projeto também atende o Visual Studio 2015. Arquivos `.cs` e `.xaml` novos precisam
entrar no `YouTube.csproj`; o que está em `Assets` é incluído sozinho.

## Linha de comando
No *Developer PowerShell for Visual Studio*, dentro da pasta `YouTube`:

```powershell
msbuild YouTube.csproj /restore /p:Configuration=Release /p:Platform=ARM /p:TargetPlatformVersion=10.0.16299.0 /p:AppxBundle=Never /p:AppxPackageSigningEnabled=false /p:SkipDiscordBridge=true "/p:SolutionDir=$((Resolve-Path ..).Path)\\"
```

Para PC, troque `ARM` por `x64` ou `x86`. O pacote aparece em `YouTube\AppPackages`, ainda sem assinatura.

Se a compilação parar com `MSB3644`, falta o pacote 4.5: acrescente `SkipDiscordBridge`.

A compilação Release passa pelo .NET Native e leva alguns minutos. No Visual Studio, abra `YouTube.sln`, escolha a
plataforma e use *Projeto > Loja > Criar Pacotes de Aplicativos*.

## Assinar
A chave que assinou os pacotes anteriores não vem no código-fonte, e nunca deve vir. Crie uma com o mesmo nome que está
em `Publisher` no `Package.appxmanifest`:

```powershell
$c = New-SelfSignedCertificate -Type Custom -Subject "CN=zemonkamin" -KeyUsage DigitalSignature -FriendlyName "YouTube UWP" -CertStoreLocation "Cert:\CurrentUser\My" -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
```

```powershell
Export-Certificate -Cert $c -FilePath YouTube.cer
```

```powershell
signtool sign /fd SHA256 /sha1 $c.Thumbprint AppPackages\caminho\do\pacote.appx
```

Aumente o `Version` do `Package.appxmanifest` a cada pacote: o Windows recusa um pacote diferente com o mesmo número.

## Um pacote para todas as plataformas
Compile ARM, x64 e x86 como acima, ponha os três `.appx` sem assinatura numa pasta e, no mesmo PowerShell:

```powershell
makeappx bundle /d pasta /p YouTube_x86_x64_arm.appxbundle /bv 4.0.0.1
```

Os três pacotes e o `/bv` precisam ter a mesma versão. Assine o `.appxbundle` como um pacote. Os arquivos de
`Dependencies` não vão dentro dele: um aparelho que nunca teve o app ainda precisa deles antes.

## Instalar no celular
1. Em *Configurações > Atualização e segurança > Para desenvolvedores*, ative o **Modo de desenvolvedor**.
2. Copie para o celular o `.appx`, o `.cer` e a pasta `Dependencies` do pacote.
3. Na primeira instalação, abra os três arquivos de `Dependencies` (ARM) e depois o `.cer`.
4. Abra o `.appx`. O celular costuma não mostrar progresso; espere um ou dois minutos.

Instale **por cima** do app que já existe. Desinstalar apaga os logins e os downloads.
