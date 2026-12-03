# IP Config

App Windows portatile per cambiare al volo indirizzo IP, subnet, gateway e DNS delle schede di rete,
con profili salvati e raggruppati per cliente o impianto. Pensata per il lavoro in cantiere
(processori, touch panel, switch, reti AV).

## Funzioni (v0.1)

- Profili statici o DHCP, raggruppati per cliente/impianto, con ricerca
- Applicazione con un clic, da tastiera (Ctrl+1…9) o dal menu dell'icona nella tray
- Stato della scheda: IP attuale, gateway, DNS, MAC, velocità
- Imposta DHCP, abilita/disabilita la scheda, copia la configurazione attuale in un profilo
- Strumenti: ping e scansione della subnet (IP, nome host, MAC)
- Tema chiaro e scuro, finestra ridimensionabile: dimensioni, posizione e tema vengono ricordati
- Importa/esporta profili in JSON (con la ricerca attiva esporti solo i profili visibili)
- Riduci a icona → la finestra va nella tray; clic sull'icona per riaprirla

## Requisiti

- Windows 10 o 11
- Visual Studio 2026 con il carico di lavoro **Sviluppo per desktop .NET** (.NET 10)

## Aprire e avviare il progetto

1. Apri `IpConfig.slnx` con Visual Studio.
2. L'app chiede i privilegi di amministratore (servono per cambiare IP): la prima volta che premi
   **Avvia**, Visual Studio propone di riavviarsi come amministratore. Accetta.
   In alternativa: tasto destro sull'icona di Visual Studio → *Esegui come amministratore*.
3. Premi **F5** (o il pulsante ▶ Avvia).

## Creare l'eseguibile portatile

In Visual Studio: tasto destro sul progetto **IpConfig** → **Pubblica** → scegli il profilo
**Portatile** → **Pubblica**.

Trovi `IpConfig.exe` in `IpConfig\bin\Portatile\`. È un unico file che contiene già .NET, quindi
funziona su qualsiasi PC Windows 64 bit senza installare nulla. Puoi copiarlo su una chiavetta.

## Dove vengono salvati i dati

`profiles.json` e `settings.json` vengono creati **accanto all'eseguibile**, così l'app resta
portatile. Se la cartella non è scrivibile si usa `%AppData%\IpConfig`.

## Struttura del codice

```
IpConfig/
├─ MainWindow.xaml        interfaccia (solo grafica)
├─ ViewModels/            logica dell'interfaccia (MainViewModel)
├─ Models/                Profile, AdapterInfo, AppSettings, ScanResult
├─ Services/
│  ├─ NetworkService.cs   lettura schede (WMI) e applicazione profili (netsh)
│  ├─ ToolsService.cs     ping e scansione subnet
│  ├─ Storage.cs          salvataggio profili e impostazioni
│  ├─ ThemeService.cs     tema chiaro/scuro
│  └─ TrayService.cs      icona e menu nella tray
├─ Themes/                colori (Light/Dark) e stili dei controlli
└─ Mvvm/                  classi di base
```

## Prossimi passi

- Riconoscimento automatico dei dispositivi Crestron nella scansione
- Più indirizzi IP sulla stessa scheda
- Avvio con Windows

## Nota sulla licenza

Progetto scritto da zero, ispirato alle funzionalità di
[Simple IP Config](https://github.com/KurtisLiggett/Simple-IP-Config) (GPL-3.0), senza riutilizzarne il codice.
