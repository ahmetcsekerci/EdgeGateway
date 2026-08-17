# syntax=docker/dockerfile:1

# ---------- Aşama 1: React SPA derlemesi ----------
# ÖNEMLİ: Arayüz burada derlenir. Daha önce imaj, depoya işlenmiş (commit edilmiş)
# wwwroot çıktısını olduğu gibi kopyalıyordu; bu yüzden frontend kaynak kodundaki
# değişiklikler `npm run build` elle çalıştırılmadıkça tarayıcıya HİÇ ulaşmıyordu.
FROM --platform=$BUILDPLATFORM node:22-alpine AS frontend
WORKDIR /frontend

COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund

COPY frontend/ ./
# Vite çıktısı ../src/EdgeGateway.Host/wwwroot altına yazılır (vite.config.ts).
RUN npm run build

# ---------- Aşama 2: .NET derlemesi (SDK) ----------
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG TARGETARCH
WORKDIR /src

# Çözüm dosyası src/ altındaki projeleri referans alır; bu nedenle proje dosyaları
# /src/src/... hiyerarşisine kopyalanır. Önce yalnızca .csproj dosyaları
# kopyalanır (katman önbelleği için).
COPY src/EdgeGateway.Core/EdgeGateway.Core.csproj src/EdgeGateway.Core/
COPY src/EdgeGateway.Infrastructure.Sqlite/EdgeGateway.Infrastructure.Sqlite.csproj src/EdgeGateway.Infrastructure.Sqlite/
COPY src/EdgeGateway.Infrastructure.Retention/EdgeGateway.Infrastructure.Retention.csproj src/EdgeGateway.Infrastructure.Retention/
COPY src/EdgeGateway.Host/EdgeGateway.Host.csproj src/EdgeGateway.Host/
RUN case "$TARGETARCH" in amd64) RID=linux-x64 ;; arm64) RID=linux-arm64 ;; *) echo "Unsupported TARGETARCH: $TARGETARCH" >&2; exit 1 ;; esac \
    && dotnet restore src/EdgeGateway.Host/EdgeGateway.Host.csproj -r "$RID" -p:PublishReadyToRun=true

# Tüm kaynakları çözümün beklediği /src/src/ konumuna kopyala.
COPY src/ src/

# QuestPDF'nin yerel oluşturma motoru Native AOT'u henüz desteklemediği için
# framework-dependent ASP.NET yayını kullanılır. Bu, PDF rapor motorunu amd64 ve
# arm64 Linux görüntülerinde aynı Dockerfile ile çalıştırır.
RUN case "$TARGETARCH" in amd64) RID=linux-x64 ;; arm64) RID=linux-arm64 ;; *) echo "Unsupported TARGETARCH: $TARGETARCH" >&2; exit 1 ;; esac \
    && dotnet publish src/EdgeGateway.Host/EdgeGateway.Host.csproj -c Release -r "$RID" \
    --no-restore \
    -p:PublishAot=false \
    -p:EdgePublishReadyToRun=true \
    -p:UseAppHost=false \
    -o /app/publish

# Derlenmiş React SPA'yı publish çıktısına kopyala (aşama 1'den — asla bayat değil).
COPY --from=frontend /src/EdgeGateway.Host/wwwroot/ /app/publish/wwwroot/

# Veri dizinini build aşamasında (shell içeren SDK görüntüsünde) oluştur;
# chiseled görüntüde shell bulunmadığından final aşamada RUN komutu çalışmaz.
RUN mkdir -p /data/logs /data/certificates /data/backups /data/reports /data/ha

# ---------- Aşama 3: ASP.NET çalışma zamanı ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0-noble AS final
WORKDIR /app

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    ASPNETCORE_URLS=http://0.0.0.0:8080 \
    EDGE_DATA_PATH=/data

COPY --from=build /app/publish/ .
# Modbus keşif takma-ad haritası (register → insan-okunur Tag ID).
COPY docs/modbus_register_map.json ./
# /data dizinini non-root çalışma zamanı kullanıcısının sahipliğinde kopyala.
COPY --from=build --chown=$APP_UID:$APP_UID /data /data

USER $APP_UID

EXPOSE 8080

ENTRYPOINT ["dotnet", "EdgeGateway.Host.dll"]
