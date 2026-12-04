# Pulso

Widget desktop per Windows x64, scritto in C# con WPF. Mostra utilizzo della CPU, memoria RAM, spazio e attività dei dischi, temperature e velocità delle ventole sui dispositivi compatibili.

## Avvio

Installa .NET Desktop Runtime 8 x64 per Windows. Estrai lo ZIP della release e avvia `Pulso.exe`. La rotella apre le impostazioni, dove trovi anche il numero di versione. La [guida del widget](src/LEGGIMI.txt) descrive i sensori, l’avvio automatico e le opzioni di visualizzazione.

## Compilazione

Su Windows con un SDK .NET compatibile con .NET 8, esegui questo comando dalla cartella principale del repository.

```powershell
dotnet publish src/Pulso.csproj -c Release -o release
```

I sorgenti sono in `src/`. L’eseguibile portatile viene generato in `release/`, esclusa da Git. Per preparare una nuova release, aggiorna `Version` in [Pulso.csproj](src/Pulso.csproj), compila e allega alla release uno ZIP con `Pulso.exe`, la guida e le [licenze dei componenti](src/Licenze.txt).
