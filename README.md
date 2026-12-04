# Pulso

Widget desktop per Windows x64, scritto in C# con WPF. Mostra utilizzo della CPU, memoria RAM, spazio e attività dei dischi, temperature e velocità delle ventole sui dispositivi compatibili.

<img width="331" height="432" alt="01" src="https://github.com/user-attachments/assets/7aee00cd-b9d0-4e5d-898f-83661d1e6a33" />


## Avvio

Installa .NET Desktop Runtime 8 x64 per Windows. Estrai lo ZIP della release e avvia `Pulso.exe`. La rotella apre le impostazioni, dove trovi anche il numero di versione. La [guida del widget](src/LEGGIMI.txt) descrive i sensori, l’avvio automatico e le opzioni di visualizzazione.

## Compilazione

Su Windows con un SDK .NET compatibile con .NET 8, esegui questo comando dalla cartella principale del repository.

```powershell
dotnet publish src/Pulso.csproj -c Release -o release
```
