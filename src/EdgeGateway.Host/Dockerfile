# syntax=docker/dockerfile:1

# ---------- Aşama 1: Derleme (SDK) ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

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

RUN dotnet restore EdgeGateway.sln

# Tüm kaynakları çözümün beklediği /src/src/ konumuna kopyala.
COPY src/ src/

# ARM64 Linux için self-contained Native AOT yayınla.
RUN dotnet publish src/EdgeGateway.Host/EdgeGateway.Host.csproj -c Release \
    -r linux-arm64 \
    --self-contained true \
    -p:PublishAot=true \
    -p:StripSymbols=true \
    -o /app/publish

# React SPA statik dosyalarını (wwwroot) publish çıktısına kopyala.
# Vite build çıktısı src/EdgeGateway.Host/wwwroot/ altındadır.
COPY src/EdgeGateway.Host/wwwroot/ /app/publish/wwwroot/

# Veri dizinini build aşamasında (shell içeren SDK görüntüsünde) oluştur;
# chiseled görüntüde shell bulunmadığından final aşamada RUN komutu çalışmaz.
# İzinler, final aşamasındaki non-root çalışma zamanı kullanıcısına uygun olarak
# COPY --chown=$APP_UID:$APP_UID ile verilecek.
RUN mkdir -p /data && chmod 755 /data

# ---------- Aşama 2: Çalışma zamanı (chiseled runtime-deps) ----------
# Chiseled görüntü yalnızca native binary'nin ihtiyacı olan kütüphaneleri içerir
# ve varsayılan olarak non-root "app" kullanıcısıyla (UID 1654) çalışır.
FROM mcr.microsoft.com/dotnet/runtime-deps:8.0-noble-chiseled-arm64v8 AS final
WORKDIR /app

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1

COPY --from=build /app/publish/ .
# /data dizinini build aşamasından, non-root çalışma zamanı kullanıcısının
# sahipliğinde kopyala.
COPY --from=build --chown=$APP_UID:$APP_UID /data /data

# NOT: Chiseled görüntüde /bin/sh YOKTUR.
# Docker Compose healthcheck komutları bu container içinde çalışamaz.
# Orchestrator seviyesinde healthcheck için ayrı bir sidecar veya
# cloudflared'in TCP-level ulaşılabilirlik kontrolü kullanılmalıdır.
ENTRYPOINT ["/app/EdgeGateway.Host"]
