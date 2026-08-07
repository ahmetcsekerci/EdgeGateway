/**
 * Kod bölme (React.lazy) ile yüklenen sayfa parçaları getirilirken gösterilen
 * yükleme iskeleti. Uygulama kabuğu (kenar çubuğu) görünür kalırken yalnızca
 * içerik alanı bu iskeletle değişir — ani boşluk/atlama yerine yumuşak geçiş.
 */
export default function PageFallback() {
  return (
    <div
      className="flex h-full w-full flex-col gap-4 p-6 animate-pulse"
      role="status"
      aria-live="polite"
      aria-busy="true"
    >
      <span className="sr-only">Yükleniyor…</span>

      {/* Başlık şeridi */}
      <div className="h-8 w-56 rounded-md bg-slate-700/40" />

      {/* Üst kart satırı */}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {Array.from({ length: 4 }).map((_, i) => (
          <div key={i} className="h-24 rounded-lg bg-slate-700/30" />
        ))}
      </div>

      {/* Ana içerik bloğu */}
      <div className="flex-1 rounded-lg bg-slate-700/20" />
    </div>
  );
}
