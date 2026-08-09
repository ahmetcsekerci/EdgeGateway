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
WORKDIR /src

# Hedef mimari BuildKit tarafından sağlanır (amd64 / arm64).
ARG TARGETARCH

# Native AOT derlemesi için gerekli önkoşullar: clang (linker) ve zlib başlıkları.
RUN apt-get update \
    && apt-get install -y --no-install-recommends clang zlib1g-dev \
    && rm -rf /var/lib/apt/lists/*

# Çözüm dosyası src/ altındaki projeleri referans alır; bu nedenle proje dosyaları
# /src/src/... hiyerarşisine kopyalanır. Önce yalnızca .csproj dosyaları
# kopyalanır (katman önbelleği için).
COPY src/EdgeGateway.Core/EdgeGateway.Core.csproj src/EdgeGateway.Core/
COPY src/EdgeGateway.Infrastructure.Sqlite/EdgeGateway.Infrastructure.Sqlite.csproj src/EdgeGateway.Infrastructure.Sqlite/
COPY src/EdgeGateway.Infrastructure.Retention/EdgeGateway.Infrastructure.Retention.csproj src/EdgeGateway.Infrastructure.Retention/
COPY src/EdgeGateway.Host/EdgeGateway.Host.csproj src/EdgeGateway.Host/
COPY EdgeGateway.sln .

RUN dotnet restore EdgeGateway.sln -r linux-$TARGETARCH

# Tüm kaynakları çözümün beklediği /src/src/ konumuna kopyala.
COPY src/ src/

# Hedef mimari için self-contained Native AOT yayınla.
RUN dotnet publish src/EdgeGateway.Host/EdgeGateway.Host.csproj -c Release \
    -r linux-$TARGETARCH \
    --self-contained true \
    -p:PublishAot=true \
    -p:StripSymbols=true \
    -o /app/publish

# Derlenmiş React SPA'yı publish çıktısına kopyala (aşama 1'den — asla bayat değil).
COPY --from=frontend /src/EdgeGateway.Host/wwwroot/ /app/publish/wwwroot/

# Veri dizinini build aşamasında (shell içeren SDK görüntüsünde) oluştur;
# chiseled görüntüde shell bulunmadığından final aşamada RUN komutu çalışmaz.
RUN mkdir -p /data/logs /data/certificates /data/backups

# ---------- Aşama 3: Çalışma zamanı (chiseled runtime-deps) ----------
# Chiseled görüntü yalnızca native binary'nin ihtiyacı olan kütüphaneleri içerir
# ve varsayılan olarak non-root "app" kullanıcısıyla (UID 1654) çalışır.
# Etiket çoklu mimari (multi-arch) manifesti olduğundan amd64 ve arm64'te çalışır.
FROM mcr.microsoft.com/dotnet/runtime-deps:8.0-noble-chiseled AS final
WORKDIR /app

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    ASPNETCORE_URLS=http://0.0.0.0:8080 \
    EDGE_DATA_PATH=/data

COPY --from=build /app/publish/ .
# Modbus keşif takma-ad haritası (register → insan-okunur Tag ID).
COPY docs/modbus_register_map.json ./
# /data dizinini non-root çalışma zamanı kullanıcısının sahipliğinde kopyala.
COPY --from=build --chown=$APP_UID:$APP_UID /data /data

EXPOSE 8080

# NOT: Chiseled görüntüde /bin/sh YOKTUR — shell tabanlı Docker healthcheck
# bu konteynerde çalışamaz. Sağlık kontrolü dışarıdan yapılmalıdır:
#   curl -f http://localhost:8080/health
# veya orkestratör seviyesinde (Kubernetes httpGet probe /health ve /ready).

ENTRYPOINT ["/app/EdgeGateway.Host"]
