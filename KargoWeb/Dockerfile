# escape=`
# KargoWeb - API Gateway (ASP.NET MVC 5 + REST API + saga tüketicisi), Windows konteyneri (IIS)
# Derleme bağlamı çözüm klasörüdür: docker/docker-compose.yml ile derlenir.

# ---------- 1. aşama: derleme ----------
FROM mcr.microsoft.com/dotnet/framework/sdk:4.8-windowsservercore-ltsc2022 AS derleme
WORKDIR C:\kaynak
COPY . .
RUN nuget restore KargoTakipSistemi.sln
RUN msbuild KargoWeb\KargoWeb.csproj /p:Configuration=Release /p:DeployOnBuild=true `
    /p:DeployDefaultTarget=WebPublish /p:WebPublishMethod=FileSystem `
    /p:PublishUrl=C:\yayin /p:DeleteExistingFiles=true

# ---------- 2. aşama: çalıştırma (IIS + ASP.NET 4.8) ----------
FROM mcr.microsoft.com/dotnet/framework/aspnet:4.8-windowsservercore-ltsc2022
SHELL ["powershell", "-Command"]

# Servisler gibi: site C:\uygulama\site, loglar ortak volume C:\uygulama\Logs
RUN Import-Module WebAdministration; `
    Set-ItemProperty 'IIS:\Sites\Default Web Site' -Name physicalPath -Value 'C:\uygulama\site'; `
    Set-ItemProperty 'IIS:\AppPools\DefaultAppPool' -Name processModel.identityType -Value LocalSystem

COPY --from=derleme C:\yayin C:\uygulama\site

# Web.config'teki servis adresleri yerelde localhost:45xxx; konteyner ağında servis adları kullanılır
RUN $f = 'C:\uygulama\site\Web.config'; `
    (Get-Content $f -Raw) `
        -replace 'localhost:45595', 'kargoservice' `
        -replace 'localhost:45039', 'paketservice' `
        -replace 'localhost:45264', 'iadeservice' `
    | Set-Content $f -Encoding UTF8

EXPOSE 80
