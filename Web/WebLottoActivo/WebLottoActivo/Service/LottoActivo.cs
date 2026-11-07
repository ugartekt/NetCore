using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Internal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WebLottoActivo.DBContext;
using WebLottoActivo.Models;
using WebLottoActivo.Models.ViewModels;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace WebLottoActivo.Service
{
    public class LottoActivo : Interfaces.ILottoActivo
    {
        private readonly IServiceScopeFactory _scopeFactory;

        // Orden fisico de la rueda (ruleta americana: 0, 00, 1-36), expresado como
        // IDs de LottoActivoAnimal (37 = Delfin = casilla "0", 38 = Ballena = casilla "00").
        // Verificado contra sorteos reales: "desplazamiento" = distancia circular minima
        // en este arreglo entre el animalito actual y el del sorteo anterior.
        private static readonly int[] WheelAnimalIds = new int[]
        {
            37,28,9,26,30,11,7,20,32,17,5,22,34,15,3,24,36,13,1,38,
            27,10,25,29,12,8,19,31,18,6,21,33,16,4,23,35,14,2
        };

        private static TimeSpan ParseTimeSafe(string hora)
        {
            if (string.IsNullOrEmpty(hora)) return TimeSpan.Zero;

            // Try parse common formats including 24h and 12h with AM/PM
            // Try DateTime parse first (handles "02:00PM", "2:00 PM", etc.)
            if (DateTime.TryParse(hora, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var dt))
            {
                return dt.TimeOfDay;
            }

            // try HH:mm[:ss] numeric split
            var parts = hora.Split(':');
            if (parts.Length >= 2)
            {
                if (int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m))
                {
                    int s = 0;
                    if (parts.Length >= 3) int.TryParse(parts[2], out s);
                    return new TimeSpan(h, m, s);
                }
            }

            // fallback: try TimeSpan parse
            if (TimeSpan.TryParse(hora, out var ts)) return ts;
            return TimeSpan.Zero;
        }

        public LottoActivo(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public async Task<(int minYear, int maxYear)> GetAvailableYearRangeAsync()
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Use aggregation to get min/max fecha and parse years
            var minFecha = await db.lottoActivoResultados.MinAsync(r => (string)r.fecha);
            var maxFecha = await db.lottoActivoResultados.MaxAsync(r => (string)r.fecha);
            if (string.IsNullOrEmpty(minFecha) || string.IsNullOrEmpty(maxFecha)) return (DateTime.Today.Year, DateTime.Today.Year);
            int minYear = DateTime.TryParse(minFecha, out var d1) ? d1.Year : DateTime.Today.Year;
            int maxYear = DateTime.TryParse(maxFecha, out var d2) ? d2.Year : DateTime.Today.Year;
            return (minYear, maxYear);
        }

        public async Task<bool> InsertResultadoAsync(LottoActivoResultado lottoActivoResultado)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                await db.lottoActivoResultados.AddAsync(lottoActivoResultado);
                await db.SaveChangesAsync();

                return true;

            }
            catch (Exception ex)
            {
                var mensaje = $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
                return false;
            }

        }

        public async Task<LottoActivoResultado> UltimoAnimalitoDesplazamientoAsync()
        {
            LottoActivoResultado lottoActivoResultado = null;
            try
            {

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                lottoActivoResultado = await db.lottoActivoResultados
                                                                .OrderByDescending(t => t.id)
                                                                .FirstOrDefaultAsync();


                return lottoActivoResultado; // Devuelve objeto vacío si no se encuentra
            }
            catch (Exception ex)
            {
                var mensaje = $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
                return lottoActivoResultado; // Devuelve objeto vacío en caso de error
            }
    // Additional comment for clarity
        }
        public async Task<List<LottoActivoAnimal>> ListLottoAnimal()
        {
            List<LottoActivoAnimal> listLottoActivoAnimal = new List<LottoActivoAnimal>();
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                listLottoActivoAnimal = await db.lottoActivoAnimals.OrderBy(x => x.id).ToListAsync();


                return listLottoActivoAnimal ?? new List<LottoActivoAnimal>(); // Devuelve objeto vacío si no se encuentra
            }
            catch (Exception ex)
            {
                var mensaje = $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
                return new List<LottoActivoAnimal>(); // Devuelve objeto vacío en caso de error
            }
        }

        public async Task<List<DesplazamientoResumen>> ListCantidadDesplazamientoAsync(int? year = null, int? month = null)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                // Optional filter by year/month (fecha stored as yyyy-MM-dd)
                string filterPrefix = null;
                if (year.HasValue && month.HasValue)
                {
                    filterPrefix = year.Value + "-" + month.Value.ToString("D2") + "-";
                }

                // Load filtered results ordered by fecha,hora,id
                var raw = await db.lottoActivoResultados
                                  .AsNoTracking()
                                  .Where(r => string.IsNullOrEmpty(filterPrefix) ? true : r.fecha.StartsWith(filterPrefix))
                                  .Select(r => new { r.id, r.fecha, r.hora, r.desplazamiento })
                                  .ToListAsync();

                // parse hora into TimeSpan safely and order in memory to ensure correct chronological ordering
                var all = raw.Select(r => new
                {
                    r.id,
                    r.fecha,
                    r.hora,
                    r.desplazamiento,
                    Time = ParseTimeSafe(r.hora)
                })
                .OrderBy(r => r.fecha)
                .ThenBy(r => r.Time)
                .ThenBy(r => r.id)
                .ToList();

                // Build map: baseDesplazamiento -> list of posterior desplazamientos in chronological order
                var map = new Dictionary<int, List<int>>();
                var mapCount = new Dictionary<int, int>();
                var mapMaxFecha = new Dictionary<int, string>();

                for (int i = 0; i < all.Count; i++)
                {
                    var baseRow = all[i];
                    int baseVal = baseRow.desplazamiento;
                    if (!map.ContainsKey(baseVal)) { map[baseVal] = new List<int>(); mapCount[baseVal] = 0; }
                    // "all" está ordenado cronológicamente ascendente, así que la última vez que
                    // baseVal aparece como baseRow deja aquí la fecha real de su última aparición.
                    mapMaxFecha[baseVal] = baseRow.fecha;

                    // include subsequent records until and including first different desplazamiento encountered
                    for (int j = i + 1; j < all.Count; j++)
                    {
                        var posterior = all[j];
                        map[baseVal].Add(posterior.desplazamiento);
                        mapCount[baseVal]++;
                        if (posterior.desplazamiento != baseVal)
                        {
                            break; // stop for this baseRow
                        }
                    }
                }

                var result = map.Select(kv => new DesplazamientoResumen
                {
                    Desplazamiento = kv.Key,
                    DesplazamientosPosteriores = string.Join(",", kv.Value),
                    Cantidad = mapCount.ContainsKey(kv.Key) ? mapCount[kv.Key] : 0,
                    Fecha = mapMaxFecha.ContainsKey(kv.Key) ? mapMaxFecha[kv.Key] : null
                })
                .OrderBy(x => x.Desplazamiento)
                .ToList();

                return result;
            }
            catch (Exception ex)
            {
                var mensaje = $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
                return new List<DesplazamientoResumen>();
            }
        }

        public async Task<List<DesplazamientoDiario>> ListDesplazamientoDiarioAsync( string date)
        {
            List<DesplazamientoDiario> listDesplazamientoDiario = new List<DesplazamientoDiario>();
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                listDesplazamientoDiario = await db.lottoActivoResultados
                                                .Where(r => r.fecha == date)
                                                .OrderBy(r => r.id)
                                                .Select(r => new DesplazamientoDiario
                                                {
                                                    Nombre = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.nombre : null,
                                                    ImageB64 = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.image : null,
                                                    LottoActivoAnimalId = r.lottoActivoAnimalId,
                                                    Desplazamiento = r.desplazamiento,
                                                    Hora = r.hora
                                                })
                                                .ToListAsync();

                return listDesplazamientoDiario ?? new List<DesplazamientoDiario>(); // Devuelve objeto vacío si no se encuentra
            }
            catch (Exception ex)
            {
                var mensaje = $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
                return new List<DesplazamientoDiario>(); // Devuelve objeto vacío en caso de error
            }
        }

        public async Task<List<DesplazamientoResumen>> ListDesplazamientoSeguidoAsync()
        {
            List<DesplazamientoResumen> listDesplazamientoResumen = new List<DesplazamientoResumen>();
            try
            {
                string date = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");
                string dateOld = DateTime.Now.AddDays(-2).ToString("yyyy-MM-dd");
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                listDesplazamientoResumen = await db.lottoActivoResultados
                                            .Where(r => r.fecha.CompareTo(dateOld) >= 0 && r.fecha.CompareTo(date) <= 0)
                                            .GroupBy(r => r.desplazamiento)
                                            .Where(g => g.Count() >= 2)
                                            .Select(g => new DesplazamientoResumen
                                            {
                                                Desplazamiento = g.Key,
                                                Cantidad = g.Count()
                                            })
                                            .OrderByDescending(x => x.Cantidad)
                                            .ToListAsync();


                return listDesplazamientoResumen ?? new List<DesplazamientoResumen>(); // Devuelve objeto vacío si no se encuentra
            }
            catch (Exception ex)
            {
                var mensaje = $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
                return new List<DesplazamientoResumen>(); // Devuelve objeto vacío en caso de error
            }
        }

        public async Task<List<CantidadTotalAnimalitos>> TotalHistorialAnimalito(int? year = null, int? month = null)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                // Filter resultados by optional year/month
                var resultadosQuery = db.lottoActivoResultados.AsQueryable();
                if (year.HasValue && month.HasValue)
                {
                    string monthStr = month.Value.ToString("D2");
                    string prefix = year.Value + "-" + monthStr + "-";
                    resultadosQuery = resultadosQuery.Where(r => r.fecha.StartsWith(prefix));
                }

                var resultado = await db.lottoActivoAnimals
                                    .GroupJoin(
                                        resultadosQuery,
                                        animal => animal.id,
                                        resultado => resultado.lottoActivoAnimalId,
                                        (animal, resultados) => new { animal, resultados }
                                    )
                                    .Select(grupo => new CantidadTotalAnimalitos
                                    {
                                        Id = (int)grupo.animal.id,
                                        Nombre = grupo.animal.nombre,
                                        ImageB64 = grupo.animal.image,
                                        Cantidad = grupo.resultados.Count(),
                                        UltimaFecha = grupo.resultados.Max(r => r.fecha)
                                    })
                                    .OrderByDescending(x => x.Cantidad)
                                    .ToListAsync();

                return resultado ?? new List<CantidadTotalAnimalitos>();
            }
            catch (Exception ex)
            {
                var mensaje = $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
                return new List<CantidadTotalAnimalitos>();
            }
        }

        public async Task<List<Models.ViewModels.AnimalitoResumen>> ListCantidadAnimalitoAsync(int? year = null, int? month = null)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                // Optional filter by year/month (fecha stored as yyyy-MM-dd)
                string filterPrefix = null;
                if (year.HasValue && month.HasValue)
                {
                    filterPrefix = year.Value + "-" + month.Value.ToString("D2") + "-";
                }

                var raw = await db.lottoActivoResultados
                                  .AsNoTracking()
                                  .Where(r => string.IsNullOrEmpty(filterPrefix) ? true : r.fecha.StartsWith(filterPrefix))
                                  .Select(r => new { r.id, r.fecha, r.hora, r.lottoActivoAnimalId, AnimalName = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.nombre : null, AnimalImage = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.image : null })
                                  .ToListAsync();

                var all = raw.Select(r => new
                {
                    r.id,
                    r.fecha,
                    r.hora,
                    AnimalId = r.lottoActivoAnimalId,
                    Nombre = r.AnimalName,
                    AnimalImage = r.AnimalImage,
                    Time = ParseTimeSafe(r.hora)
                })
                .OrderBy(r => r.fecha)
                .ThenBy(r => r.Time)
                .ThenBy(r => r.id)
                .ToList();

                // Build map: animalId -> list of posterior animalIds in chronological order
                var map = new Dictionary<int, List<int>>();
                var mapCount = new Dictionary<int, int>();
                var mapMaxFecha = new Dictionary<int, string>();
                var mapName = new Dictionary<int, string>();
                var mapImage = new Dictionary<int, string>();

                for (int i = 0; i < all.Count; i++)
                {
                    var baseRow = all[i];
                    int baseVal = baseRow.AnimalId;
                    if (!map.ContainsKey(baseVal))
                    {
                        map[baseVal] = new List<int>();
                        mapCount[baseVal] = 0;
                        mapName[baseVal] = baseRow.Nombre;
                        mapImage[baseVal] = baseRow.AnimalImage;
                    }
                    // "all" está ordenado cronológicamente ascendente, así que la última vez que
                    // baseVal aparece como baseRow deja aquí la fecha real de su última aparición.
                    mapMaxFecha[baseVal] = baseRow.fecha;

                    for (int j = i + 1; j < all.Count; j++)
                    {
                        var posterior = all[j];
                        map[baseVal].Add(posterior.AnimalId);
                        mapCount[baseVal]++;
                        if (posterior.AnimalId != baseVal)
                        {
                            break;
                        }
                    }
                }

                var result = map.Select(kv => new Models.ViewModels.AnimalitoResumen
                {
                    AnimalId = kv.Key,
                    Nombre = mapName.ContainsKey(kv.Key) ? mapName[kv.Key] : null,
                    ImageB64 = mapImage.ContainsKey(kv.Key) ? mapImage[kv.Key] : null,
                    AnimalPosteriores = kv.Value.Select(id => new Models.ViewModels.AnimalPosterior
                    {
                        AnimalId = id,
                        Nombre = mapName.ContainsKey(id) ? mapName[id] : null,
                        ImageB64 = mapImage.ContainsKey(id) ? mapImage[id] : null
                    }).ToList(),
                    Cantidad = mapCount.ContainsKey(kv.Key) ? mapCount[kv.Key] : 0,
                    UltimaFecha = mapMaxFecha.ContainsKey(kv.Key) ? mapMaxFecha[kv.Key] : null
                })
                .OrderBy(x => x.AnimalId)
                .ToList();

                return result;
            }
            catch (Exception ex)
            {
                var mensaje = $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
                return new List<Models.ViewModels.AnimalitoResumen>();
            }
        }

        public async Task<Models.ViewModels.SeguimientoHorarioViewModel> SeguimientoHorarioAsync(int hour,int? year = null, int? month = null)
        {
            try
            {
                // treat 0 as 'all' (no filter)
                if (year.HasValue && year.Value == 0) year = null;
                if (month.HasValue && month.Value == 0) month = null;
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                // Filter by optional year/month
                var query = db.lottoActivoResultados.AsNoTracking().AsQueryable();
                if (year.HasValue && month.HasValue)
                {
                    string prefix = year.Value + "-" + month.Value.ToString("D2") + "-";
                    query = query.Where(r => r.fecha.StartsWith(prefix));
                }

                // materialize filtered results and compute metrics in memory to be tolerant with hora formats
                var all = await query.ToListAsync();

                // frequency at the requested hour (parse hora safely). "hora" es texto, así que se
                // ordena por fecha y por ParseTimeSafe (no por el texto, que ordenaría mal
                // p.ej. "11:00AM" antes que "07:00PM").
                var freqAtHour = all
                    .Where(r => ParseTimeSafe(r.hora).Hours == hour)
                    .OrderByDescending(x => x.fecha)
                    .ThenByDescending(x => ParseTimeSafe(x.hora))
                    .ToList();

                // Veces reales que cada animal/desplazamiento salio en esta hora (dentro del filtro).
                var vecesPorAnimal = freqAtHour.GroupBy(f => f.lottoActivoAnimalId)
                    .ToDictionary(g => g.Key, g => g.Count());

                var animalesLookup = await db.lottoActivoAnimals.AsNoTracking().ToListAsync();
                var animalPorId = animalesLookup.Where(a => a.id.HasValue).ToDictionary(a => a.id.Value, a => a);

                // El dia (del mes) en que salio cada sorteo, para mostrar "13|17|30" en las tablas de repetidos.
                int DiaDelMes(string fecha) => DateTime.TryParseExact(fecha, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Day : 0;

                // Un candidato por cada sorteo real de esta hora (sin deduplicar), mas reciente primero.
                var candidatos = freqAtHour.Select(f =>
                {
                    var animal = animalPorId.GetValueOrDefault(f.lottoActivoAnimalId);
                    return new Models.ViewModels.SeguimientoHorarioCandidate
                    {
                        AnimalId = f.lottoActivoAnimalId,
                        Nombre = animal?.nombre,
                        ImageB64 = animal?.image,
                        Veces = vecesPorAnimal.GetValueOrDefault(f.lottoActivoAnimalId, 0),
                        Desplazamiento = f.desplazamiento,
                        Dia = DiaDelMes(f.fecha)
                    };
                }).ToList();

                // Animales que se repitieron en esta hora, con los dias en que salieron (mas reciente primero).
                var animalesRepetidos = freqAtHour.GroupBy(f => f.lottoActivoAnimalId)
                    .Where(g => g.Count() > 1)
                    .Select(g =>
                    {
                        var animal = animalPorId.GetValueOrDefault(g.Key);
                        var ordenados = g.OrderBy(x => x.fecha).ThenBy(x => ParseTimeSafe(x.hora)).ToList();
                        return new Models.ViewModels.AnimalRepetidoHorario
                        {
                            AnimalId = g.Key,
                            Nombre = animal?.nombre,
                            ImageB64 = animal?.image,
                            Dias = string.Join("|", ordenados.Select(x => DiaDelMes(x.fecha))),
                            Cantidad = ordenados.Count,
                            UltimaFecha = ordenados.Last().fecha
                        };
                    })
                    .OrderByDescending(a => a.UltimaFecha)
                    .ToList();

                // Desplazamientos que se repitieron en esta hora, con los dias en que salieron (mas reciente primero).
                var desplazamientosRepetidos = freqAtHour.GroupBy(f => f.desplazamiento)
                    .Where(g => g.Count() > 1)
                    .Select(g =>
                    {
                        var ordenados = g.OrderBy(x => x.fecha).ThenBy(x => ParseTimeSafe(x.hora)).ToList();
                        return new Models.ViewModels.DesplazamientoRepetidoHorario
                        {
                            Desplazamiento = g.Key,
                            Dias = string.Join("|", ordenados.Select(x => DiaDelMes(x.fecha))),
                            Cantidad = ordenados.Count,
                            UltimaFecha = ordenados.Last().fecha
                        };
                    })
                    .OrderByDescending(d => d.UltimaFecha)
                    .ToList();

                return new Models.ViewModels.SeguimientoHorarioViewModel
                {
                    Candidatos = candidatos,
                    AnimalesRepetidos = animalesRepetidos,
                    DesplazamientosRepetidos = desplazamientosRepetidos
                };
            }
            catch
            {
                return new Models.ViewModels.SeguimientoHorarioViewModel();
            }
        }

        public async Task<List<Models.ViewModels.Occurrence>> GetOccurrencesAsync(int animalId, int? year = null, int? month = null)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var query = db.lottoActivoResultados.AsNoTracking().Where(r => r.lottoActivoAnimalId == animalId).AsQueryable();
                if (year.HasValue && month.HasValue)
                {
                    var prefix = year.Value + "-" + month.Value.ToString("D2") + "-";
                    query = query.Where(r => r.fecha.StartsWith(prefix));
                }

                // "hora" se guarda como texto (ej. "07:00PM"), así que se materializa primero y se
                // ordena en memoria con ParseTimeSafe para respetar el orden cronológico real
                // (un ORDER BY de texto pondría "11:00AM" antes que "07:00PM").
                var raw = await query.Select(r => new
                                     {
                                         r.id,
                                         r.fecha,
                                         r.hora,
                                         r.desplazamiento,
                                         AnimalNombre = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.nombre : null,
                                         AnimalImageB64 = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.image : null
                                     })
                                     .ToListAsync();

                var rows = raw.OrderByDescending(r => r.fecha).ThenByDescending(r => ParseTimeSafe(r.hora))
                              .Select(r => new Models.ViewModels.Occurrence
                              {
                                  Id = r.id,
                                  Fecha = r.fecha,
                                  Hora = r.hora,
                                  Desplazamiento = r.desplazamiento,
                                  Dias = 0,
                                  AnimalNombre = r.AnimalNombre,
                                  AnimalImageB64 = r.AnimalImageB64
                              })
                              .ToList();

                // compute Dias on the descending-ordered list: for each row, Dias = curr.Date - nextOlder.Date
                // rows are ordered descending by fecha,hora (newest first)
                for (int i = 0; i < rows.Count; i++)
                {
                    if (i == rows.Count - 1)
                    {
                        // oldest record, no older to compare
                        rows[i].Dias = 0;
                        continue;
                    }
                    DateTime? curr = DateTime.TryParse(rows[i].Fecha, out var cd) ? cd : (DateTime?)null;
                    DateTime? nextOlder = DateTime.TryParse(rows[i + 1].Fecha, out var nd) ? nd : (DateTime?)null;
                    if (curr.HasValue && nextOlder.HasValue)
                    {
                        rows[i].Dias = (curr.Value.Date - nextOlder.Value.Date).Days;
                    }
                    else
                    {
                        rows[i].Dias = 0;
                    }
                }

                // Animalito Posterior: el animal (y desplazamiento) que salio cronologicamente
                // despues de cada ocurrencia de este animal.
                if (rows.Count > 0)
                {
                    var secuencia = await db.lottoActivoResultados.AsNoTracking()
                                            .OrderBy(r => r.id)
                                            .Select(r => new
                                            {
                                                r.id,
                                                r.desplazamiento,
                                                AnimalNombre = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.nombre : null,
                                                AnimalImageB64 = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.image : null
                                            })
                                            .ToListAsync();

                    var siguientePorId = new Dictionary<int, (int? Desplazamiento, string AnimalNombre, string AnimalImageB64)>();
                    for (int i = 0; i < secuencia.Count; i++)
                    {
                        var siguienteInfo = (i + 1 < secuencia.Count)
                            ? (secuencia[i + 1].desplazamiento, secuencia[i + 1].AnimalNombre, secuencia[i + 1].AnimalImageB64)
                            : ((int?)null, (string)null, (string)null);
                        siguientePorId[secuencia[i].id] = siguienteInfo;
                    }

                    foreach (var row in rows)
                    {
                        if (siguientePorId.TryGetValue(row.Id, out var siguiente))
                        {
                            row.DesplazamientoPosterior = siguiente.Desplazamiento;
                            row.AnimalPosteriorNombre = siguiente.AnimalNombre;
                            row.AnimalPosteriorImageB64 = siguiente.AnimalImageB64;
                        }
                    }
                }

                return rows;
            }
            catch
            {
                return new List<Models.ViewModels.Occurrence>();
            }
        }

        public async Task<List<Models.ViewModels.Occurrence>> GetOccurrencesByDesplazamientoAsync(int desplazamiento, int? year = null, int? month = null)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var query = db.lottoActivoResultados.AsNoTracking().Where(r => r.desplazamiento == desplazamiento).AsQueryable();
                if (year.HasValue && month.HasValue)
                {
                    var prefix = year.Value + "-" + month.Value.ToString("D2") + "-";
                    query = query.Where(r => r.fecha.StartsWith(prefix));
                }

                // ver comentario equivalente en GetOccurrencesAsync: "hora" es texto y no se puede
                // ordenar cronológicamente en el propio SQL, se materializa y se ordena en memoria.
                var raw = await query.Select(r => new
                                     {
                                         r.id,
                                         r.fecha,
                                         r.hora,
                                         r.desplazamiento,
                                         AnimalNombre = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.nombre : null,
                                         AnimalImageB64 = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.image : null
                                     })
                                     .ToListAsync();

                var rows = raw.OrderByDescending(r => r.fecha).ThenByDescending(r => ParseTimeSafe(r.hora))
                              .Select(r => new Models.ViewModels.Occurrence
                              {
                                  Id = r.id,
                                  Fecha = r.fecha,
                                  Hora = r.hora,
                                  Desplazamiento = r.desplazamiento,
                                  Dias = 0,
                                  AnimalNombre = r.AnimalNombre,
                                  AnimalImageB64 = r.AnimalImageB64
                              })
                              .ToList();

                // compute Dias on descending list
                for (int i = 0; i < rows.Count; i++)
                {
                    if (i == rows.Count - 1)
                    {
                        rows[i].Dias = 0;
                        continue;
                    }
                    DateTime? curr = DateTime.TryParse(rows[i].Fecha, out var cd) ? cd : (DateTime?)null;
                    DateTime? nextOlder = DateTime.TryParse(rows[i + 1].Fecha, out var nd) ? nd : (DateTime?)null;
                    if (curr.HasValue && nextOlder.HasValue)
                    {
                        rows[i].Dias = (curr.Value.Date - nextOlder.Value.Date).Days;
                    }
                    else
                    {
                        rows[i].Dias = 0;
                    }
                }

                // Desplazamiento Posterior: el desplazamiento del resultado que salio
                // cronologicamente despues de cada ocurrencia (sin filtrar por desplazamiento).
                if (rows.Count > 0)
                {
                    var secuencia = await db.lottoActivoResultados.AsNoTracking()
                                            .OrderBy(r => r.id)
                                            .Select(r => new
                                            {
                                                r.id,
                                                r.desplazamiento,
                                                AnimalNombre = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.nombre : null,
                                                AnimalImageB64 = r.LottoActivoAnimal != null ? r.LottoActivoAnimal.image : null
                                            })
                                            .ToListAsync();

                    var siguientePorId = new Dictionary<int, (int? Desplazamiento, string AnimalNombre, string AnimalImageB64)>();
                    for (int i = 0; i < secuencia.Count; i++)
                    {
                        var siguienteInfo = (i + 1 < secuencia.Count)
                            ? (secuencia[i + 1].desplazamiento, secuencia[i + 1].AnimalNombre, secuencia[i + 1].AnimalImageB64)
                            : ((int?)null, (string)null, (string)null);
                        siguientePorId[secuencia[i].id] = siguienteInfo;
                    }

                    foreach (var row in rows)
                    {
                        if (siguientePorId.TryGetValue(row.Id, out var siguiente))
                        {
                            row.DesplazamientoPosterior = siguiente.Desplazamiento;
                            row.AnimalPosteriorNombre = siguiente.AnimalNombre;
                            row.AnimalPosteriorImageB64 = siguiente.AnimalImageB64;
                        }
                    }
                }

                return rows;
            }
            catch
            {
                return new List<Models.ViewModels.Occurrence>();
            }
        }

        public async Task<ProximaRondaViewModel> GetProximaRondaAsync()
        {
            try
            {
                var ultimo = await UltimoAnimalitoDesplazamientoAsync();
                if (ultimo == null) return new ProximaRondaViewModel();

                int total = WheelAnimalIds.Length;
                int posActual = Array.IndexOf(WheelAnimalIds, ultimo.lottoActivoAnimalId);
                if (posActual < 0) return new ProximaRondaViewModel();

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var animales = await db.lottoActivoAnimals.AsNoTracking().ToListAsync();
                var animalPorId = animales.Where(a => a.id.HasValue).ToDictionary(a => a.id.Value, a => a);

                var items = new List<ProximaRondaItem>();
                for (int offset = 1; offset <= total / 2; offset++)
                {
                    int idxDer = (posActual + offset) % total;
                    int idxIzq = ((posActual - offset) % total + total) % total;

                    var animalDer = animalPorId.GetValueOrDefault(WheelAnimalIds[idxDer]);
                    var animalIzq = animalPorId.GetValueOrDefault(WheelAnimalIds[idxIzq]);

                    items.Add(new ProximaRondaItem
                    {
                        Offset = offset,
                        AnimalIzqId = WheelAnimalIds[idxIzq],
                        AnimalIzqNombre = animalIzq?.nombre,
                        AnimalIzqImageB64 = animalIzq?.image,
                        AnimalDerId = WheelAnimalIds[idxDer],
                        AnimalDerNombre = animalDer?.nombre,
                        AnimalDerImageB64 = animalDer?.image
                    });
                }

                var animalActual = animalPorId.GetValueOrDefault(ultimo.lottoActivoAnimalId);

                return new ProximaRondaViewModel
                {
                    UltimoAnimalId = ultimo.lottoActivoAnimalId,
                    UltimoAnimalNombre = animalActual?.nombre,
                    UltimoAnimalImageB64 = animalActual?.image,
                    UltimoDesplazamiento = ultimo.desplazamiento,
                    UltimaFecha = ultimo.fecha,
                    UltimaHora = ultimo.hora,
                    Items = items
                };
            }
            catch
            {
                return new ProximaRondaViewModel();
            }
        }

        public async Task<PrediccionViewModel> GetPrediccionAsync(int dias = 3)
        {
            try
            {
                if (dias <= 0) dias = 3;

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var all = await db.lottoActivoResultados.AsNoTracking()
                                  .Select(r => new { r.id, r.fecha, r.hora, r.desplazamiento, r.lottoActivoAnimalId })
                                  .ToListAsync();

                var hoy = DateTime.Today;
                string cutoff = hoy.AddDays(-(dias - 1)).ToString("yyyy-MM-dd");

                var desplazamientos = new List<PrediccionItem>();
                for (int d = 0; d <= 19; d++)
                {
                    var filas = all.Where(r => r.desplazamiento == d)
                                   .OrderByDescending(r => r.fecha).ThenByDescending(r => ParseTimeSafe(r.hora))
                                   .ToList();
                    var ultimo = filas.FirstOrDefault();
                    int diasSinSalir = (ultimo != null && DateTime.TryParse(ultimo.fecha, out var uf))
                        ? (hoy - uf.Date).Days
                        : int.MaxValue;
                    int frecuencia = filas.Count(r => r.fecha.CompareTo(cutoff) >= 0);

                    desplazamientos.Add(new PrediccionItem
                    {
                        DesplazamientoValor = d,
                        Nombre = d.ToString("D2"),
                        UltimaFecha = ultimo?.fecha,
                        UltimaHora = ultimo?.hora,
                        DiasSinSalir = diasSinSalir,
                        FrecuenciaUltimosDias = frecuencia,
                        EsCandidato = diasSinSalir >= dias
                    });
                }

                var animales = await db.lottoActivoAnimals.AsNoTracking().OrderBy(a => a.id).ToListAsync();
                var animalitos = new List<PrediccionItem>();
                foreach (var animal in animales)
                {
                    if (!animal.id.HasValue) continue;
                    var filas = all.Where(r => r.lottoActivoAnimalId == animal.id.Value)
                                   .OrderByDescending(r => r.fecha).ThenByDescending(r => ParseTimeSafe(r.hora))
                                   .ToList();
                    var ultimo = filas.FirstOrDefault();
                    int diasSinSalir = (ultimo != null && DateTime.TryParse(ultimo.fecha, out var uf))
                        ? (hoy - uf.Date).Days
                        : int.MaxValue;
                    int frecuencia = filas.Count(r => r.fecha.CompareTo(cutoff) >= 0);

                    animalitos.Add(new PrediccionItem
                    {
                        AnimalId = animal.id,
                        Nombre = animal.nombre,
                        ImageB64 = animal.image,
                        UltimaFecha = ultimo?.fecha,
                        UltimaHora = ultimo?.hora,
                        DiasSinSalir = diasSinSalir,
                        FrecuenciaUltimosDias = frecuencia,
                        EsCandidato = diasSinSalir >= dias
                    });
                }

                return new PrediccionViewModel
                {
                    Dias = dias,
                    Desplazamientos = desplazamientos.OrderByDescending(x => x.DiasSinSalir).ToList(),
                    Animalitos = animalitos.OrderByDescending(x => x.DiasSinSalir).ToList()
                };
            }
            catch
            {
                return new PrediccionViewModel();
            }
        }

        public async Task<RepeticionViewModel> GetRepeticionAsync(string date, int desfase = 2, int ventana = 30, int ritmo = 2, int ventanaRitmo = 10)
        {
            try
            {
                if (desfase <= 0) desfase = 2;
                if (!new[] { 7, 15, 30, 45, 60 }.Contains(ventana)) ventana = 30;
                if (ritmo < 1 || ritmo > 5) ritmo = 2;
                if (ventanaRitmo != 7 && ventanaRitmo != 10) ventanaRitmo = 10;
                if (!DateTime.TryParse(date, out var fecha)) fecha = DateTime.Today;
                string fechaStr = fecha.ToString("yyyy-MM-dd");
                string origenStr = fecha.AddDays(-desfase).ToString("yyyy-MM-dd");

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var all = await db.lottoActivoResultados.AsNoTracking()
                                  .OrderBy(r => r.id)
                                  .Select(r => new { r.fecha, r.hora, r.lottoActivoAnimalId })
                                  .ToListAsync();
                var animalPorId = (await db.lottoActivoAnimals.AsNoTracking().ToListAsync())
                                  .Where(a => a.id.HasValue)
                                  .ToDictionary(a => a.id.Value, a => a);

                var porDia = all.GroupBy(r => r.fecha)
                                .ToDictionary(g => g.Key, g => g.Select(r => (Hora: r.hora, AnimalId: r.lottoActivoAnimalId)).ToList());

                // Estadísticas solo con los días completos de la ventana anteriores a la fecha consultada
                string inicioStr = fecha.AddDays(-ventana).ToString("yyyy-MM-dd");
                var diasCompletos = porDia.Keys.Where(f => f.CompareTo(inicioStr) >= 0 && f.CompareTo(fechaStr) < 0)
                                               .OrderBy(f => f).ToList();

                List<(HashSet<int> Hoy, HashSet<int> Prev, string Dia, string DiaPrev)> Pares(int lag)
                {
                    var pares = new List<(HashSet<int>, HashSet<int>, string, string)>();
                    foreach (var dia in diasCompletos)
                    {
                        if (!DateTime.TryParse(dia, out var d)) continue;
                        string prev = d.AddDays(-lag).ToString("yyyy-MM-dd");
                        if (!porDia.ContainsKey(prev)) continue;
                        pares.Add((porDia[dia].Select(x => x.AnimalId).ToHashSet(),
                                   porDia[prev].Select(x => x.AnimalId).ToHashSet(), dia, prev));
                    }
                    return pares;
                }

                double Tasa(List<(HashSet<int> Hoy, HashSet<int> Prev, string Dia, string DiaPrev)> pares)
                {
                    int candidatos = pares.Sum(p => p.Prev.Count);
                    int aciertos = pares.Sum(p => p.Prev.Count(p.Hoy.Contains));
                    return candidatos == 0 ? 0 : (double)aciertos / candidatos;
                }

                var paresDesfase = Pares(desfase);
                double tasaBase = Enumerable.Range(15, 16).Select(lag => Tasa(Pares(lag))).Average();

                // Por hora: en qué hora del día cae la repetición, y de qué hora del día origen viene
                var destino = new Dictionary<string, RepeticionHora>();
                var origen = new Dictionary<string, RepeticionHora>();
                foreach (var p in paresDesfase)
                {
                    foreach (var (hora, animalId) in porDia[p.Dia])
                    {
                        if (!destino.TryGetValue(hora, out var h)) destino[hora] = h = new RepeticionHora { Hora = hora };
                        h.Total++;
                        if (p.Prev.Contains(animalId)) h.Aciertos++;
                    }
                    foreach (var (hora, animalId) in porDia[p.DiaPrev])
                    {
                        if (!origen.TryGetValue(hora, out var h)) origen[hora] = h = new RepeticionHora { Hora = hora };
                        h.Total++;
                        if (p.Hoy.Contains(animalId)) h.Aciertos++;
                    }
                }

                // Candidatos: animalitos del día origen y si ya salieron en la fecha consultada
                var filasHoy = porDia.GetValueOrDefault(fechaStr) ?? new List<(string Hora, int AnimalId)>();
                var candidatos = (porDia.GetValueOrDefault(origenStr) ?? new List<(string Hora, int AnimalId)>())
                    .GroupBy(x => x.AnimalId)
                    .Select(g =>
                    {
                        var animal = animalPorId.GetValueOrDefault(g.Key);
                        var salidaHoy = filasHoy.Where(x => x.AnimalId == g.Key).Select(x => x.Hora).ToList();
                        return new RepeticionCandidato
                        {
                            AnimalId = g.Key,
                            Nombre = animal?.nombre,
                            ImageB64 = animal?.image,
                            HorasOrigen = string.Join(", ", g.Select(x => x.Hora)),
                            YaSalio = salidaHoy.Any(),
                            HoraHoy = string.Join(", ", salidaHoy)
                        };
                    })
                    .ToList();

                // Patrones: un patrón "sale" cuando todos los animalitos de sus horas en el día origen
                // vuelven a salir "desfase" días después
                var patronesDb = await db.lottoActivoPatrones.AsNoTracking().OrderBy(p => p.codigo).ToListAsync();
                var setHoy = filasHoy.Select(x => x.AnimalId).ToHashSet();
                var patrones = new List<RepeticionPatron>();
                foreach (var p in patronesDb)
                {
                    var horas = p.horas.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                       .OrderBy(ParseTimeSafe).ToList();

                    bool Salio(string diaDestino)
                    {
                        if (!DateTime.TryParse(diaDestino, out var d)) return false;
                        if (!porDia.TryGetValue(diaDestino, out var filasDestino)) return false;
                        if (!porDia.TryGetValue(d.AddDays(-desfase).ToString("yyyy-MM-dd"), out var filasOrigen)) return false;
                        var destinoSet = filasDestino.Select(x => x.AnimalId).ToHashSet();
                        return horas.All(h => filasOrigen.Any(x => x.Hora == h && destinoSet.Contains(x.AnimalId)));
                    }

                    // Última vez: se busca en todo el histórico anterior a la fecha consultada
                    var historico = porDia.Keys.Where(f => f.CompareTo(fechaStr) < 0).Where(Salio).ToList();
                    var ultima = historico.Max();

                    var filasOrigenHoy = porDia.GetValueOrDefault(origenStr) ?? new List<(string Hora, int AnimalId)>();
                    patrones.Add(new RepeticionPatron
                    {
                        Id = p.id,
                        Codigo = p.codigo,
                        Horas = horas,
                        Veces = diasCompletos.Count(Salio),
                        VecesTotal = historico.Count,
                        UltimaFecha = ultima,
                        DiasSinSalir = ultima != null ? (fecha - DateTime.Parse(ultima)).Days : null,
                        Animalitos = horas.Select(h =>
                        {
                            var fila = filasOrigenHoy.FirstOrDefault(x => x.Hora == h);
                            var animal = fila.Hora != null ? animalPorId.GetValueOrDefault(fila.AnimalId) : null;
                            return new RepeticionCandidato
                            {
                                AnimalId = fila.AnimalId,
                                Nombre = animal?.nombre,
                                ImageB64 = animal?.image,
                                HorasOrigen = h,
                                YaSalio = animal != null && setHoy.Contains(fila.AnimalId),
                                HoraHoy = string.Join(", ", filasHoy.Where(x => animal != null && x.AnimalId == fila.AnimalId).Select(x => x.Hora))
                            };
                        }).ToList()
                    });
                }

                var ordenados = all.OrderBy(r => r.fecha).ThenBy(r => ParseTimeSafe(r.hora))
                                   .Select(r => (r.fecha, r.hora, r.lottoActivoAnimalId)).ToList();

                return new RepeticionViewModel
                {
                    Fecha = fechaStr,
                    FechaOrigen = origenStr,
                    Desfase = desfase,
                    Ventana = ventana,
                    TasaHistorica = Tasa(paresDesfase),
                    TasaBase = tasaBase,
                    DiasAnalizados = paresDesfase.Count,
                    Candidatos = candidatos,
                    PorHoraDestino = destino.Values.OrderBy(h => ParseTimeSafe(h.Hora)).ToList(),
                    PorHoraOrigen = origen.Values.OrderBy(h => ParseTimeSafe(h.Hora)).ToList(),
                    HorasSorteo = all.Select(r => r.hora).Distinct().OrderBy(ParseTimeSafe).ToList(),
                    Patrones = patrones,
                    Pronostico = CalcularPronostico(ordenados.Where(r => r.fecha.CompareTo(fechaStr) <= 0).ToList(), animalPorId),
                    Ritmo = CalcularRitmo(porDia, ordenados, animalPorId, fecha, ritmo, ventanaRitmo),
                    D2 = CalcularD2(porDia, animalPorId, fecha)
                };
            }
            catch
            {
                return new RepeticionViewModel();
            }
        }

        // Pronóstico para los próximos 11 sorteos (lo que dura una jugada), mirando los 84 sorteos anteriores (7 días).
        // Cada estrategia se prueba en todo el histórico: % de veces que al menos 1 de sus 3 animalitos salió.
        private static RepeticionPronostico CalcularPronostico(List<(string Fecha, string Hora, int AnimalId)> sorteos,
                                                               Dictionary<int, LottoActivoAnimal> animalPorId)
        {
            const int N = 11, Semana = 84, Dia = 12;
            var pronostico = new RepeticionPronostico
            {
                Sorteos = N,
                TasaAzar = 1 - Math.Pow((animalPorId.Count - 3.0) / animalPorId.Count, N)
            };
            if (sorteos.Count < Semana + Dia) return pronostico;

            var seq = sorteos.Select(s => s.AnimalId).ToList();
            var ids = animalPorId.Keys.OrderBy(id => id).ToList();

            // Sorteos transcurridos desde la última salida de cada animalito antes de la posición i
            Dictionary<int, int> UltimaSalida(int i)
            {
                var ls = ids.ToDictionary(id => id, _ => int.MaxValue);
                int pendientes = ids.Count;
                for (int k = 1; k <= i && pendientes > 0; k++)
                {
                    if (ls.TryGetValue(seq[i - k], out var v) && v == int.MaxValue) { ls[seq[i - k]] = k; pendientes--; }
                }
                return ls;
            }

            var estrategias = new (string Nombre, string Descripcion, Func<int, List<(int Id, string Motivo)>> Elegir)[]
            {
                ("Zona media", "Salieron 2 veces en los últimos 84 sorteos y no en los últimos 12", i =>
                {
                    var cnt = seq.Skip(i - Semana).Take(Semana).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
                    var ult12 = seq.Skip(i - Dia).Take(Dia).ToHashSet();
                    var ls = UltimaSalida(i);
                    return ids.OrderBy(a => Math.Abs(cnt.GetValueOrDefault(a) - 2)).ThenBy(a => ult12.Contains(a)).ThenByDescending(a => ls[a]).ThenBy(a => a)
                              .Take(3).Select(a => (a, $"{cnt.GetValueOrDefault(a)} en 7 días")).ToList();
                }),
                ("Repetición con desfase", "Salieron hace 13 a 24 sorteos (el día anterior a ayer) y son frecuentes en la semana", i =>
                {
                    var cnt = seq.Skip(i - Semana).Take(Semana).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
                    var d2 = seq.Skip(i - 2 * Dia).Take(Dia).ToList();
                    var ls = UltimaSalida(i);
                    return ids.OrderByDescending(a => d2.Count(x => x == a) * 10 + cnt.GetValueOrDefault(a)).ThenBy(a => ls[a]).ThenBy(a => a)
                              .Take(3).Select(a =>
                              {
                                  int hace = Enumerable.Range(Dia + 1, Dia).FirstOrDefault(k => seq[i - k] == a);
                                  return (a, hace > 0 ? $"hace {hace} sorteos" : $"{cnt.GetValueOrDefault(a)} en 7 días");
                              }).ToList();
                }),
                ("Más frecuentes", "Los que más salieron en los últimos 84 sorteos", i =>
                {
                    var cnt = seq.Skip(i - Semana).Take(Semana).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
                    var ls = UltimaSalida(i);
                    return ids.OrderByDescending(a => cnt.GetValueOrDefault(a)).ThenBy(a => ls[a]).ThenBy(a => a)
                              .Take(3).Select(a => (a, $"{cnt.GetValueOrDefault(a)} en 7 días")).ToList();
                })
            };

            RepeticionCandidato Candidato(int id, string motivo, int? desde = null)
            {
                var animal = animalPorId.GetValueOrDefault(id);
                var c = new RepeticionCandidato { AnimalId = id, Nombre = animal?.nombre, ImageB64 = animal?.image, HorasOrigen = motivo };
                if (desde.HasValue)
                {
                    var salida = Enumerable.Range(desde.Value, Math.Min(N, seq.Count - desde.Value)).FirstOrDefault(k => seq[k] == id, -1);
                    c.YaSalio = salida >= 0;
                    c.HoraHoy = salida >= 0 ? $"{sorteos[salida].Fecha.Substring(5)} {sorteos[salida].Hora}" : null;
                }
                return c;
            }

            int fin = seq.Count;
            int inicioPrueba = Semana + Dia;
            foreach (var e in estrategias)
            {
                // Prueba sobre todo el histórico con ventana de N sorteos completos
                int pruebas = 0, aciertos = 0, pruebasSemana = 0, aciertosSemana = 0;
                for (int i = inicioPrueba; i + N <= fin; i++)
                {
                    var siguientes = seq.Skip(i).Take(N).ToHashSet();
                    bool acierto = e.Elegir(i).Any(x => siguientes.Contains(x.Id));
                    pruebas++; if (acierto) aciertos++;
                    if (i >= fin - N - Semana) { pruebasSemana++; if (acierto) aciertosSemana++; }
                }

                int anterior = fin - N;
                pronostico.Listas.Add(new RepeticionPronosticoLista
                {
                    Nombre = e.Nombre,
                    Descripcion = e.Descripcion,
                    Animalitos = e.Elegir(fin).Select(x => Candidato(x.Id, x.Motivo)).ToList(),
                    TasaHistorica = pruebas == 0 ? 0 : (double)aciertos / pruebas,
                    TasaSemana = pruebasSemana == 0 ? 0 : (double)aciertosSemana / pruebasSemana,
                    AnteriorDesde = $"{sorteos[anterior - 1].Fecha} {sorteos[anterior - 1].Hora}",
                    Anterior = e.Elegir(anterior).Select(x => Candidato(x.Id, x.Motivo, anterior)).ToList()
                });
            }

            var ultima = UltimaSalida(fin);
            pronostico.Evitar = ids.OrderByDescending(a => ultima[a]).ThenBy(a => a).Take(3)
                                   .Select(a => Candidato(a, ultima[a] == int.MaxValue ? "nunca" : $"{ultima[a]} sorteos sin salir")).ToList();
            pronostico.Desde = $"{sorteos[fin - 1].Fecha} {sorteos[fin - 1].Hora}";
            return pronostico;
        }

        // Jugada D-2 filtrada: animalitos que salieron UNA vez hace 2 días y NO salieron ayer; primero los que tampoco
        // salieron hace 3 ni 4 días, luego por hora en el día origen. La pareja son los 2 primeros y el trío los 3 primeros.
        // Análisis 2025-12 a 2026-11: cada candidato sale ~33% (base 27.6%); pareja completa 12.5% vs 7.1% al azar,
        // todos los meses por encima. Se prueba con los 11 primeros sorteos de cada día (8AM a 6PM).
        private static RepeticionD2 CalcularD2(Dictionary<string, List<(string Hora, int AnimalId)>> porDia,
                                               Dictionary<int, LottoActivoAnimal> animalPorId, DateTime fecha)
        {
            const int N = 11, SorteosDia = 12;
            static string F(DateTime d) => d.ToString("yyyy-MM-dd");
            var vacio = new List<(string Hora, int AnimalId)>();
            var cache = new Dictionary<string, List<(string Hora, int AnimalId)>>();
            List<(string Hora, int AnimalId)> Dia(DateTime d)
            {
                string k = F(d);
                if (!cache.TryGetValue(k, out var filas))
                    cache[k] = filas = (porDia.GetValueOrDefault(k) ?? vacio).OrderBy(x => ParseTimeSafe(x.Hora)).ToList();
                return filas;
            }
            HashSet<int> Primeros(DateTime d) => Dia(d).Take(N).Select(x => x.AnimalId).ToHashSet();

            List<(int Id, string Hora)> Elegir(DateTime dia)
            {
                var origen = Dia(dia.AddDays(-2));
                var ayer = Dia(dia.AddDays(-1)).Select(x => x.AnimalId).ToHashSet();
                var d34 = Dia(dia.AddDays(-3)).Concat(Dia(dia.AddDays(-4))).Select(x => x.AnimalId).ToHashSet();
                var veces = origen.GroupBy(x => x.AnimalId).ToDictionary(g => g.Key, g => g.Count());
                // OrderBy es estable: dentro de cada grupo se mantiene el orden por hora
                return origen.Where(x => veces[x.AnimalId] == 1 && !ayer.Contains(x.AnimalId))
                             .OrderBy(x => d34.Contains(x.AnimalId))
                             .Select(x => (x.AnimalId, x.Hora)).ToList();
            }

            RepeticionCandidato Candidato(int id, string horaOrigen, DateTime dia)
            {
                var animal = animalPorId.GetValueOrDefault(id);
                var salida = Dia(dia).Take(N).Where(x => x.AnimalId == id).Select(x => x.Hora).ToList();
                return new RepeticionCandidato
                {
                    AnimalId = id,
                    Nombre = animal?.nombre,
                    ImageB64 = animal?.image,
                    HorasOrigen = horaOrigen,
                    YaSalio = salida.Any(),
                    HoraHoy = string.Join(", ", salida)
                };
            }

            var d2 = new RepeticionD2
            {
                FechaOrigen = F(fecha.AddDays(-2)),
                FechaAyer = F(fecha.AddDays(-1)),
                AyerIncompleto = Dia(fecha.AddDays(-1)).Count < SorteosDia,
                Sorteos = N
            };
            var actual = Elegir(fecha);
            d2.Candidatos = actual.Select(x => Candidato(x.Id, x.Hora, fecha)).ToList();
            var d34Hoy = Dia(fecha.AddDays(-3)).Concat(Dia(fecha.AddDays(-4))).Select(x => x.AnimalId).ToHashSet();
            d2.SalieronD3D4 = actual.Select(x => x.Id).Where(d34Hoy.Contains).ToHashSet();

            // Prueba histórica: días anteriores con los 4 días previos completos y al menos N sorteos
            double T = animalPorId.Count;
            static double C2(double n) => n * (n - 1) / 2;
            static double C3(double n) => n * (n - 1) * (n - 2) / 6;
            string fechaStr = F(fecha), desde30 = F(fecha.AddDays(-30));
            int pruebasPar = 0, parDos = 0, parUno = 0, pruebasTrio = 0, trioTres = 0, trioDos = 0, racha = 0;
            double azParDos = 0, azParUno = 0, azTrioTres = 0, azTrioDos = 0;
            foreach (var diaStr in porDia.Keys.Where(k => k.CompareTo(fechaStr) < 0).OrderBy(k => k))
            {
                if (!DateTime.TryParse(diaStr, out var dia) || Dia(dia).Count < N) continue;
                if (Enumerable.Range(1, 4).Any(k => Dia(dia.AddDays(-k)).Count < SorteosDia)) continue;
                var lista = Elegir(dia).Select(x => x.Id).ToList();
                var salieron = Primeros(dia);
                double n = salieron.Count;
                if (lista.Count >= 2)
                {
                    int a = lista.Take(2).Count(salieron.Contains);
                    pruebasPar++;
                    if (a == 2) parDos++;
                    if (a >= 1) parUno++;
                    azParDos += C2(n) / C2(T);
                    azParUno += 1 - C2(T - n) / C2(T);
                    racha = a == 2 ? 0 : racha + 1;
                    d2.RachaMaxima = Math.Max(d2.RachaMaxima, racha);
                    if (diaStr.CompareTo(desde30) >= 0) { d2.Pruebas30++; if (a == 2) d2.ParejaDos30++; }
                }
                if (lista.Count >= 3)
                {
                    int a = lista.Take(3).Count(salieron.Contains);
                    pruebasTrio++;
                    if (a == 3) trioTres++;
                    if (a >= 2) trioDos++;
                    azTrioTres += C3(n) / C3(T);
                    azTrioDos += (C3(n) + C2(n) * (T - n)) / C3(T);
                }
            }
            d2.Pruebas = pruebasPar;
            d2.RachaActual = racha;
            if (pruebasPar > 0)
            {
                d2.ParejaDos = (double)parDos / pruebasPar; d2.ParejaUno = (double)parUno / pruebasPar;
                d2.AzarParejaDos = azParDos / pruebasPar; d2.AzarParejaUno = azParUno / pruebasPar;
            }
            if (pruebasTrio > 0)
            {
                d2.TrioTres = (double)trioTres / pruebasTrio; d2.TrioDos = (double)trioDos / pruebasTrio;
                d2.AzarTrioTres = azTrioTres / pruebasTrio; d2.AzarTrioDos = azTrioDos / pruebasTrio;
            }

            // Últimos 7 días (incluida la fecha consultada si ya tiene sorteos)
            for (int k = 6; k >= 0; k--)
            {
                var dia = fecha.AddDays(-k);
                if (!Dia(dia).Any() || !Dia(dia.AddDays(-2)).Any()) continue;
                var lista = Elegir(dia);
                var salieron = Primeros(dia);
                d2.Ultimos.Add(new RepeticionD2Dia
                {
                    Fecha = F(dia),
                    Candidatos = lista.Count,
                    Pareja = lista.Take(2).Select(x => Candidato(x.Id, x.Hora, dia)).ToList(),
                    OtrosSalieron = lista.Skip(2).Where(x => salieron.Contains(x.Id)).Select(x => Candidato(x.Id, x.Hora, dia)).ToList()
                });
            }
            return d2;
        }

        // Ritmo por animalito: en los últimos "ventana" días, cuántas veces volvió a salir "dias" días después de salir.
        // Candidatos = los que salieron hace "dias" días, ordenados por esas repeticiones, su % y lo que salieron en el mes.
        // La jugada (los 3 primeros) se prueba en todo el histórico contra los 11 sorteos desde el inicio de cada día.
        private static RepeticionRitmo CalcularRitmo(Dictionary<string, List<(string Hora, int AnimalId)>> porDia,
                                                     List<(string Fecha, string Hora, int AnimalId)> sorteos,
                                                     Dictionary<int, LottoActivoAnimal> animalPorId,
                                                     DateTime fecha, int dias, int ventana)
        {
            const int N = 11;
            static string F(DateTime d) => d.ToString("yyyy-MM-dd");
            string fechaStr = F(fecha);
            var vacio = new List<(string Hora, int AnimalId)>();

            // Candidatos ordenados para la jugada. Con "todos" se agregan los demás animalitos (por frecuencia del mes)
            // y el mes cuenta también los sorteos del propio día; la prueba histórica usa solo lo conocido antes del día.
            List<(int Id, bool Candidato, int Veces, int Oportunidades, int Mes)> Elegir(DateTime dia, bool todos = false)
            {
                string diaStr = F(dia);
                var veces = new Dictionary<int, int>();
                var oportunidades = new Dictionary<int, int>();
                for (int k = ventana; k >= 1; k--)
                {
                    var d = dia.AddDays(-k);
                    string siguiente = F(d.AddDays(dias));
                    // Solo se cuentan repeticiones que ya se conocían antes del día evaluado
                    if (siguiente.CompareTo(diaStr) >= 0) continue;
                    if (!porDia.TryGetValue(F(d), out var filas) || !porDia.TryGetValue(siguiente, out var filasSig)) continue;
                    var setSig = filasSig.Select(x => x.AnimalId).ToHashSet();
                    foreach (var a in filas.Select(x => x.AnimalId).Distinct())
                    {
                        oportunidades[a] = oportunidades.GetValueOrDefault(a) + 1;
                        if (setSig.Contains(a)) veces[a] = veces.GetValueOrDefault(a) + 1;
                    }
                }

                string mesInicio = dia.ToString("yyyy-MM-01");
                var mes = porDia.Where(p => p.Key.CompareTo(mesInicio) >= 0 && (todos ? p.Key.CompareTo(diaStr) <= 0 : p.Key.CompareTo(diaStr) < 0))
                                .SelectMany(p => p.Value).GroupBy(x => x.AnimalId).ToDictionary(g => g.Key, g => g.Count());

                var origen = (porDia.GetValueOrDefault(F(dia.AddDays(-dias))) ?? vacio).Select(x => x.AnimalId).ToHashSet();
                var fila = (int a) => (Id: a, Candidato: origen.Contains(a), Veces: veces.GetValueOrDefault(a),
                                       Oportunidades: oportunidades.GetValueOrDefault(a), Mes: mes.GetValueOrDefault(a));
                var candidatos = origen.Select(fila)
                                       .OrderByDescending(x => x.Veces)
                                       .ThenByDescending(x => x.Oportunidades == 0 ? 0 : (double)x.Veces / x.Oportunidades)
                                       .ThenByDescending(x => x.Mes)
                                       .ThenBy(x => x.Id)
                                       .ToList();
                if (!todos) return candidatos;
                return candidatos.Concat(animalPorId.Keys.Where(a => !origen.Contains(a)).Select(fila)
                                                    .OrderByDescending(x => x.Mes).ThenByDescending(x => x.Veces).ThenBy(x => x.Id))
                                 .ToList();
            }

            // Probabilidad al azar de que salgan los 3 (y al menos 2) de 3 animalitos en N sorteos
            double total = animalPorId.Count;
            double q1 = Math.Pow((total - 1) / total, N), q2 = Math.Pow((total - 2) / total, N), q3 = Math.Pow((total - 3) / total, N);
            double azarTres = 1 - 3 * q1 + 3 * q2 - q3;

            var ritmo = new RepeticionRitmo
            {
                Dias = dias,
                Ventana = ventana,
                Sorteos = N,
                FechaOrigen = F(fecha.AddDays(-dias)),
                DiasGrilla = Enumerable.Range(0, ventana + 1).Select(k => F(fecha.AddDays(k - ventana))).ToList(),
                AzarTres = azarTres,
                AzarDos = azarTres + 3 * (q1 - 2 * q2 + q3)
            };

            var filasHoy = porDia.GetValueOrDefault(fechaStr) ?? vacio;
            var filasOrigen = porDia.GetValueOrDefault(ritmo.FechaOrigen) ?? vacio;
            ritmo.Filas = Elegir(fecha, todos: true).Select(x =>
            {
                var animal = animalPorId.GetValueOrDefault(x.Id);
                var salidaHoy = filasHoy.Where(f => f.AnimalId == x.Id).Select(f => f.Hora).ToList();
                return new RepeticionRitmoFila
                {
                    Animal = new RepeticionCandidato
                    {
                        AnimalId = x.Id,
                        Nombre = animal?.nombre,
                        ImageB64 = animal?.image,
                        HorasOrigen = string.Join(", ", filasOrigen.Where(f => f.AnimalId == x.Id).Select(f => f.Hora)),
                        YaSalio = salidaHoy.Any(),
                        HoraHoy = string.Join(", ", salidaHoy)
                    },
                    Apariciones = ritmo.DiasGrilla.Select(d =>
                    {
                        var horas = (porDia.GetValueOrDefault(d) ?? vacio).Where(f => f.AnimalId == x.Id).Select(f => f.Hora).ToList();
                        return horas.Any() ? string.Join(", ", horas) : null;
                    }).ToList(),
                    Candidato = x.Candidato,
                    Veces = x.Veces,
                    Oportunidades = x.Oportunidades,
                    Mes = x.Mes
                };
            }).ToList();

            // Prueba histórica: días anteriores a la fecha consultada que tienen la ventana completa de datos
            var inicioDia = new Dictionary<string, int>();
            for (int i = sorteos.Count - 1; i >= 0; i--) inicioDia[sorteos[i].Fecha] = i;
            string primero = sorteos.Count > 0 ? sorteos[0].Fecha : fechaStr;
            int pruebas = 0, tres = 0, dos = 0;
            foreach (var (diaStr, i) in inicioDia)
            {
                if (diaStr.CompareTo(fechaStr) >= 0 || i + N > sorteos.Count) continue;
                if (!DateTime.TryParse(diaStr, out var dia) || F(dia.AddDays(-ventana - dias)).CompareTo(primero) < 0) continue;
                var jugada = Elegir(dia).Take(3).Select(x => x.Id).ToList();
                if (jugada.Count < 3) continue;
                var siguientes = sorteos.GetRange(i, N).Select(s => s.AnimalId).ToHashSet();
                int aciertos = jugada.Count(siguientes.Contains);
                pruebas++;
                if (aciertos == 3) tres++;
                if (aciertos >= 2) dos++;
            }
            ritmo.Pruebas = pruebas;
            ritmo.TasaTres = pruebas == 0 ? 0 : (double)tres / pruebas;
            ritmo.TasaDos = pruebas == 0 ? 0 : (double)dos / pruebas;
            return ritmo;
        }

        // Todas las veces que salió el patrón antes de la fecha consultada, de la más reciente a la más antigua
        public async Task<List<RepeticionHistorialFila>> GetHistorialPatronAsync(int id, string date, int desfase = 2)
        {
            try
            {
                if (desfase <= 0) desfase = 2;
                if (!DateTime.TryParse(date, out var fecha)) fecha = DateTime.Today;
                string fechaStr = fecha.ToString("yyyy-MM-dd");

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var patron = await db.lottoActivoPatrones.AsNoTracking().FirstOrDefaultAsync(p => p.id == id);
                if (patron == null) return new List<RepeticionHistorialFila>();
                var horas = patron.horas.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                        .OrderBy(ParseTimeSafe).ToList();

                var all = await db.lottoActivoResultados.AsNoTracking()
                                  .Where(r => r.fecha.CompareTo(fechaStr) < 0)
                                  .OrderBy(r => r.id)
                                  .Select(r => new { r.fecha, r.hora, r.lottoActivoAnimalId })
                                  .ToListAsync();
                var animalPorId = (await db.lottoActivoAnimals.AsNoTracking().ToListAsync())
                                  .Where(a => a.id.HasValue)
                                  .ToDictionary(a => a.id.Value, a => a);
                var porDia = all.GroupBy(r => r.fecha)
                                .ToDictionary(g => g.Key, g => g.Select(r => (Hora: r.hora, AnimalId: r.lottoActivoAnimalId)).ToList());

                var filas = new List<RepeticionHistorialFila>();
                DateTime? anterior = null;
                foreach (var dia in porDia.Keys.OrderBy(f => f))
                {
                    if (!DateTime.TryParse(dia, out var d)) continue;
                    string origenStr = d.AddDays(-desfase).ToString("yyyy-MM-dd");
                    if (!porDia.TryGetValue(origenStr, out var filasOrigen)) continue;
                    var filasDestino = porDia[dia];

                    var animalitos = horas.Select(h => filasOrigen.FirstOrDefault(x => x.Hora == h)).ToList();
                    if (animalitos.Any(x => x.Hora == null || !filasDestino.Any(y => y.AnimalId == x.AnimalId))) continue;

                    filas.Add(new RepeticionHistorialFila
                    {
                        FechaOrigen = origenStr,
                        Fecha = dia,
                        Dias = anterior.HasValue ? (d - anterior.Value).Days : null,
                        Animalitos = animalitos.Select(x =>
                        {
                            var animal = animalPorId.GetValueOrDefault(x.AnimalId);
                            return new RepeticionCandidato
                            {
                                AnimalId = x.AnimalId,
                                Nombre = animal?.nombre,
                                ImageB64 = animal?.image,
                                HorasOrigen = x.Hora,
                                YaSalio = true,
                                HoraHoy = string.Join(", ", filasDestino.Where(y => y.AnimalId == x.AnimalId).Select(y => y.Hora))
                            };
                        }).ToList()
                    });
                    anterior = d;
                }

                filas.Reverse();
                return filas;
            }
            catch
            {
                return new List<RepeticionHistorialFila>();
            }
        }

        // Devuelve null si se creó, o el mensaje de error
        public async Task<string> CrearPatronAsync(string codigo, List<string> horas)
        {
            codigo = codigo?.Trim().ToUpper();
            if (string.IsNullOrEmpty(codigo)) return "El código es obligatorio.";
            if (horas == null || horas.Count < 2) return "Seleccione al menos 2 horas.";

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                if (await db.lottoActivoPatrones.AnyAsync(p => p.codigo == codigo))
                    return $"Ya existe un patrón con el código {codigo}.";

                db.lottoActivoPatrones.Add(new LottoActivoPatron
                {
                    codigo = codigo,
                    horas = string.Join(",", horas.Distinct().OrderBy(ParseTimeSafe))
                });
                await db.SaveChangesAsync();
                return null;
            }
            catch (Exception ex)
            {
                return $"HA OCURRIDO UN ERROR INTERNO: {ex.Message}";
            }
        }

        public async Task<bool> EliminarPatronAsync(int id)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var patron = await db.lottoActivoPatrones.FindAsync(id);
                if (patron == null) return false;
                db.lottoActivoPatrones.Remove(patron);
                await db.SaveChangesAsync();
                return true;
            }
            catch
            {
                return false;
            }
        }

    }
}
