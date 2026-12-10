# escape=`
# KargoService - WCF SOAP servisi (KargoServis.svc ve KargoServisV2.svc), Windows konteyneri (IIS)
# Derleme bağlamı çözüm klasörüdür: docker/docker-compose.yml ile derlenir.

# ---------- 1. aşama: derleme ----------
FROM mcr.microsoft.com/dotnet/framework/sdk:4.8-windowsservercore-ltsc2022 AS derleme
WORKDIR C:\kaynak
COPY . .
RUN nuget restore KargoTakipSistemi.sln
RUN msbuild KargoService\KargoService.csproj /p:Configuration=Release /p:DeployOnBuild=true `
    /p:DeployDefaultTarget=WebPublish /p:WebPublishMethod=FileSystem `
    /p:PublishUrl=C:\yayin /p:DeleteExistingFiles=true

# ---------- 2. aşama: çalıştırma (IIS + WCF etkin) ----------
FROM mcr.microsoft.com/dotnet/framework/wcf:4.8-windowsservercore-ltsc2022
SHELL ["powershell", "-Command"]

# Site C:\uygulama\site klasöründen yayınlanır. Uygulama logları "..\Logs" klasörüne
# yazdığı için loglar C:\uygulama\Logs'a düşer; bu klasör tüm konteynerlerin ortak volume'udur.
# Uygulama havuzu LocalSystem: ortak log volume'una yazabilsin.
RUN Import-Module WebAdministration; `
    Set-ItemProperty 'IIS:\Sites\Default Web Site' -Name physicalPath -Value 'C:\uygulama\site'; `
    Set-ItemProperty 'IIS:\AppPools\DefaultAppPool' -Name processModel.identityType -Value LocalSystem

COPY --from=derleme C:\yayin C:\uygulama\site
EXPOSE 80
