# AveMaria: Rust Server Manager, менеджер серверів Rust

**Free Rust server manager for Windows:** a web control panel to create, configure and update Rust dedicated servers, with a live console (RCON), uMod (Oxide) plugins and Harmony mods.

<!-- langs -->
<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/en.svg" width="20" alt=""> <b>English</b></summary>

**Free Rust server manager for Windows**

A control panel for Rust game servers on Windows. It creates servers, configures them, displays the console, installs plugins, and updates itself. It runs in a browser and is accessible only from this computer.

### Installation

1. [AveMaria-win-x64.zip](../../releases/latest) (the latest release)
2. Unzip the archive into a separate folder. The servers will be stored there, in the `data` folder, so you'll need at least 15 GB of free space for each server.
3. Launch `AveMaria.exe`. The panel will open in your browser at http://localhost:5080. Create a password when you log in for the first time.

You do not need to install .NET. The program does not have a digital signature, so Windows may warn you about an unknown publisher.

The program does not have its own window. To close it, click **Close the panel** in the menu. The Rust servers will continue to run, and the panel will reconnect to them the next time it is launched.

### Features

| | |
|---|---|
| **Servers** | Creating multiple servers, downloading and updating Rust via SteamCMD, starting, stopping, and automatically restarting after a crash |
| **Resources** | Separate processor cores and a memory limit for each server, load charts |
| **Console** | Real-time server log and commands |
| **server.cfg** | Fields, switches, and tags instead of manual editing. Text mode is also available |
| **uMod** | Installing uMod, searching for plugins on umod.org, and configuring them |
| **Harmony** | Harmony mods (`.dll`) without uMod: enabling on a running server, installing and updating from GitHub |
| **Kits** | Our own mod with item kits, translated into 28 of the game's languages. Description in Ukrainian: [mods/Kits](mods/Kits/README.md) |
| **Updates** | The panel automatically checks for new versions and updates with a single click, without stopping the servers |
| **Languages** | Ukrainian and 9 other languages, translated using DeepL |

### Updating mods from GitHub

On the **Plugins** tab, click **Install from GitHub** and specify the repository. The panel will download the `.dll` file from the latest release, remember the repository, and display the **Update** button when a newer version becomes available.

A `.dll` mod has full access to your computer. Only install mods from authors you trust.

### Good to know

- **Files:** Servers are stored in `data/servers/<id>`, settings in `data/config`, and panel errors in `data/panel.log`.
- **Memory:** The limit is strict. If the server exceeds it, it will crash.
- **Player access:** Open the game port and the query port (UDP) on your router. The panel and RCON are not accessible from the internet.
- **Port 5080 is in use:** Change `Port` in the `appsettings.json` file.
- **Forgot your password:** Close the panel, delete `data/auth.json`, and start the panel again.

</details>

<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/pl.svg" width="20" alt=""> <b>Polski</b></summary>

**Darmowy menedżer serwerów do gry Rust na system Windows**

Panel sterowania do serwerów gry Rust w systemie Windows. Służy do tworzenia serwerów, ich konfigurowania, wyświetlania konsoli, instalowania wtyczek oraz aktualizowania samego programu. Działa w przeglądarce i jest dostępny wyłącznie z tego komputera.

### Instalacja

1. [AveMaria-win-x64.zip](../../releases/latest) (najnowsza wersja)
2. Rozpakuj archiwum do osobnego folderu. Serwery zostaną tam zapisane w folderze `data`, więc na każdy serwer potrzebujesz co najmniej 15 GB wolnego miejsca.
3. Uruchom `AveMaria.exe`. Panel otworzy się w przeglądarce pod adresem http://localhost:5080. Podczas pierwszego logowania utwórz hasło.

Nie trzeba instalować platformy .NET. Program nie posiada podpisu cyfrowego, więc system Windows może wyświetlić ostrzeżenie o nieznanym wydawcy.

Program nie posiada własnego okna. Aby go zamknąć, kliknij **Zamknij panel** w menu. Serwery Rust będą nadal działać, a panel ponownie połączy się z nimi przy następnym uruchomieniu.

### Funkcje

| | |
|---|---|
| **Serwery** | Tworzenie wielu serwerów, pobieranie i aktualizowanie gry „Rust” za pomocą SteamCMD, uruchamianie, zatrzymywanie oraz automatyczne ponowne uruchamianie po awarii |
| **Zasoby** | Oddzielne rdzenie procesora i limit pamięci dla każdego serwera, wykresy obciążenia |
| **Konsola** | Dzienniki serwera i polecenia w czasie rzeczywistym |
| **server.cfg** | Pola, przełączniki i etykiety zamiast ręcznej edycji. Dostępny jest również tryb tekstowy |
| **uMod** | Instalacja uMod, wyszukiwanie wtyczek na stronie umod.org oraz ich konfiguracja |
| **Harmony** | Modyfikacje Harmony (`.dll`) bez uMod: włączanie na uruchomionym serwerze, instalacja i aktualizacja z serwisu GitHub |
| **Kits** | Nasz własny mod zawierający zestawy przedmiotów, przetłumaczony na 28 języków gry. Opis w języku ukraińskim: [mods/Kits](mods/Kits/README.md) |
| **Aktualizacje** | Panel automatycznie sprawdza dostępność nowych wersji i aktualizuje się jednym kliknięciem, bez konieczności wyłączania serwerów |
| **Języki** | Ukraiński i 9 innych języków, przetłumaczone za pomocą DeepL |

### Aktualizacja modów z serwisu GitHub

W zakładce **Wtyczki** kliknij **Zainstaluj z serwisu GitHub** i wybierz repozytorium. Panel pobierze plik `.dll` z najnowszej wersji, zapamięta repozytorium i wyświetli przycisk **Aktualizuj**, gdy pojawi się nowsza wersja.

Mod `.dll` ma pełny dostęp do twojego komputera. Instaluj wyłącznie mody od autorów, którym ufasz.

### Warto wiedzieć

- **Pliki:** Serwery są przechowywane w `data/servers/<id>`, ustawienia w `data/config`, a błędy panelu w `data/panel.log`.
- **Pamięć:** Limit jest ściśle określony. Jeśli serwer go przekroczy, ulegnie awarii.
- **Dostęp graczy:** Otwórz w routerze port gry oraz port zapytań (UDP). Dostęp do panelu i RCON z Internetu jest zablokowany.
- **Port 5080 jest zajęty:** Zmień `Port` w pliku `appsettings.json`.
- **Nie pamiętasz hasła?** Zamknij panel, usuń `data/auth.json` i uruchom panel ponownie.

</details>

<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/de.svg" width="20" alt=""> <b>Deutsch</b></summary>

**Kostenloser Server-Manager für das Spiel Rust unter Windows**

Ein Kontrollpanel für Rust-Spielserver unter Windows. Es erstellt Server, konfiguriert sie, zeigt die Konsole an, installiert Plugins und aktualisiert sich selbst. Es läuft in einem Browser und ist nur von diesem Computer aus zugänglich.

### Installation

1. [AveMaria-win-x64.zip](../../releases/latest) (die neueste Version)
2. Entpacken Sie das Archiv in einen separaten Ordner. Die Server werden dort im Ordner `data` gespeichert, daher benötigen Sie für jeden Server mindestens 15 GB freien Speicherplatz.
3. Starten Sie `AveMaria.exe`. Das Panel wird in Ihrem Browser unter http://localhost:5080 geöffnet. Legen Sie bei Ihrer ersten Anmeldung ein Passwort fest.

Sie müssen .NET nicht installieren. Das Programm verfügt über keine digitale Signatur, daher warnt Windows Sie möglicherweise vor einem unbekannten Herausgeber.

Das Programm verfügt über kein eigenes Fenster. Um es zu schließen, klicken Sie im Menü auf **Panel schließen**. Die Rust-Server laufen weiter, und das Panel stellt beim nächsten Start wieder eine Verbindung zu ihnen her.

### Funktionen

| | |
|---|---|
| **Server** | Mehrere Server erstellen, Rust über SteamCMD herunterladen und aktualisieren, starten, stoppen und nach einem Absturz automatisch neu starten |
| **Ressourcen** | Separate Prozessorkerne und eine Speicherbegrenzung für jeden Server, Auslastungsdiagramme |
| **Konsole** | Serverprotokolle und Befehle in Echtzeit |
| **server.cfg** | Felder, Schalter und Tags statt manueller Bearbeitung. Ein Textmodus ist ebenfalls verfügbar |
| **uMod** | uMod installieren, auf umod.org nach Plugins suchen und diese konfigurieren |
| **Harmony** | Harmony-Mods (`.dll`) ohne uMod: Aktivierung auf einem laufenden Server, Installation und Aktualisierung über GitHub |
| **Kits** | Unser eigener Mod mit Item-Kits, übersetzt in 28 Sprachen des Spiels. Beschreibung auf Ukrainisch: [mods/Kits](mods/Kits/README.md) |
| **Aktualisierungen** | Das Panel sucht automatisch nach neuen Versionen und führt Updates mit einem einzigen Klick durch, ohne die Server anzuhalten |
| **Sprachen** | Ukrainisch und 9 weitere Sprachen, übersetzt mit DeepL |

### Mods von GitHub aktualisieren

Klicken Sie auf der Registerkarte **Plugins** auf **Von GitHub installieren** und geben Sie das Repository an. Das Panel lädt die Datei `.dll` aus der neuesten Version herunter, speichert das Repository und zeigt die Schaltfläche **Aktualisieren** an, sobald eine neuere Version verfügbar ist.

Ein `.dll`-Mod hat uneingeschränkten Zugriff auf Ihren Computer. Installieren Sie nur Mods von Autoren, denen Sie vertrauen.

### Gut zu wissen

- **Dateien:** Server werden in `data/servers/<id>` gespeichert, Einstellungen in `data/config` und Fehler des Panels in `data/panel.log`.
- **Speicher:** Die Grenze ist streng. Wenn der Server sie überschreitet, stürzt er ab.
- **Spielerzugang:** Öffnen Sie den Spielport und den Abfrageport (UDP) in Ihrem Router. Das Panel und RCON sind vom Internet aus nicht erreichbar.
- **Port 5080 wird bereits verwendet:** Ändern Sie `Port` in der Datei `appsettings.json`.
- **Passwort vergessen:** Schließen Sie das Panel, löschen Sie `data/auth.json` und starten Sie das Panel erneut.

</details>

<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/fr.svg" width="20" alt=""> <b>Français</b></summary>

**Gestionnaire de serveur gratuit pour le jeu Rust sous Windows**

Un panneau de configuration pour les serveurs de jeu Rust sous Windows. Il permet de créer des serveurs, de les configurer, d'afficher la console, d'installer des plugins et de se mettre à jour automatiquement. Il fonctionne dans un navigateur et n'est accessible qu'à partir de cet ordinateur.

### Installation

1. [AveMaria-win-x64.zip](../../releases/latest) (la dernière version)
2. Décompressez l'archive dans un dossier distinct. Les serveurs y seront stockés, dans le dossier `data` ; vous aurez donc besoin d'au moins 15 Go d'espace libre pour chaque serveur.
3. Lancez `AveMaria.exe`. Le panneau s'ouvrira dans votre navigateur à l'adresse http://localhost:5080. Créez un mot de passe lors de votre première connexion.

Vous n'avez pas besoin d'installer .NET. Le programme ne dispose pas de signature numérique ; Windows pourrait donc vous avertir qu'il s'agit d'un éditeur inconnu.

Le programme ne dispose pas de fenêtre propre. Pour le fermer, cliquez sur **Fermer le panneau** dans le menu. Les serveurs Rust continueront de fonctionner, et le panneau s'y reconnectera lors de son prochain lancement.

### Fonctionnalités

| | |
|---|---|
| **Serveurs** | Création de plusieurs serveurs, téléchargement et mise à jour de Rust via SteamCMD, démarrage, arrêt et redémarrage automatique après un plantage |
| **Ressources** | Cœurs de processeur distincts et limite de mémoire pour chaque serveur, graphiques de charge |
| **Console** | Journaux et commandes du serveur en temps réel |
| **server.cfg** | Des champs, des interrupteurs et des balises au lieu d'une modification manuelle. Le mode texte est également disponible |
| **uMod** | Installation d'uMod, recherche de plugins sur umod.org et configuration de ceux-ci |
| **Harmony** | Mods Harmony (`.dll`) sans uMod : activation sur un serveur en cours d'exécution, installation et mise à jour depuis GitHub |
| **Kits** | Notre propre mod avec des kits d'objets, traduit dans 28 des langues du jeu. Description en ukrainien : [mods/Kits](mods/Kits/README.md) |
| **Mises à jour** | Le panneau vérifie automatiquement la disponibilité de nouvelles versions et effectue les mises à jour d'un simple clic, sans interrompre le fonctionnement des serveurs |
| **Langues** | En ukrainien et dans 9 autres langues, traduit à l'aide de DeepL |

### Mise à jour des mods depuis GitHub

Dans l'onglet **Plugins**, cliquez sur **Installer depuis GitHub** et indiquez le référentiel. Le panneau téléchargera le fichier `.dll` issu de la dernière version, mémorisera le référentiel et affichera le bouton **Mettre à jour** dès qu'une version plus récente sera disponible.

Un mod `.dll` dispose d'un accès complet à votre ordinateur. N'installez que les mods provenant d'auteurs en qui vous avez confiance.

### Bon à savoir

- **Fichiers:** Les serveurs sont stockés dans `data/servers/<id>`, les paramètres dans `data/config` et les erreurs du panneau dans `data/panel.log`.
- **Mémoire:** La limite est stricte. Si le serveur la dépasse, il plantera.
- **Accès des joueurs:** Ouvrez le port du jeu et le port de requête (UDP) sur votre routeur. Le panneau de configuration et RCON ne sont pas accessibles depuis Internet.
- **Le port 5080 est déjà utilisé:** Modifiez `Port` dans le fichier `appsettings.json`.
- **Mot de passe oublié:** Fermez le panneau, supprimez `data/auth.json`, puis relancez le panneau.

</details>

<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/es.svg" width="20" alt=""> <b>Español</b></summary>

**Gestor de servidores gratuito para el juego Rust en Windows**

Un panel de control para servidores del juego Rust en Windows. Crea servidores, los configura, muestra la consola, instala complementos y se actualiza automáticamente. Se ejecuta en un navegador y solo se puede acceder a él desde este ordenador.

### Instalación

1. [AveMaria-win-x64.zip](../../releases/latest) (la última versión)
2. Descomprime el archivo en una carpeta independiente. Los servidores se almacenarán allí, en la carpeta `data`, por lo que necesitarás al menos 15 GB de espacio libre para cada servidor.
3. Inicia `AveMaria.exe`. El panel se abrirá en tu navegador en http://localhost:5080. Crea una contraseña cuando inicies sesión por primera vez.

No es necesario instalar .NET. El programa no cuenta con una firma digital, por lo que es posible que Windows te avise de que se trata de un editor desconocido.

El programa no tiene ventana propia. Para cerrarlo, haz clic en **Cierra el panel** en el menú. Los servidores de Rust seguirán funcionando y el panel se volverá a conectar a ellos la próxima vez que se inicie.

### Funciones

| | |
|---|---|
| **Servidores** | Crear varios servidores, descargar y actualizar Rust a través de SteamCMD, iniciar, detener y reiniciar automáticamente tras un fallo del sistema |
| **Recursos** | Núcleos de procesador independientes y un límite de memoria para cada servidor; gráficos de carga |
| **Consola** | Registros y comandos del servidor en tiempo real |
| **server.cfg** | Campos, interruptores y etiquetas en lugar de la edición manual. También está disponible el modo de texto |
| **uMod** | Instalar uMod, buscar complementos en umod.org y configurarlos |
| **Harmony** | Mods de Harmony (`.dll`) sin uMod: activarlos en un servidor en funcionamiento, instalarlos y actualizarlos desde GitHub |
| **Kits** | Nuestro propio mod con conjuntos de objetos, traducido a 28 de los idiomas del juego. Descripción en ucraniano: [mods/Kits](mods/Kits/README.md) |
| **Actualizaciones** | El panel comprueba automáticamente si hay nuevas versiones y se actualiza con un solo clic, sin detener los servidores |
| **Idiomas** | Ucraniano y otros 9 idiomas, traducidos con DeepL |

### Actualización de mods desde GitHub

En la pestaña **Complementos**, haz clic en **Instalar desde GitHub** y especifica el repositorio. El panel descargará el archivo `.dll` de la última versión, recordará el repositorio y mostrará el botón **Actualizar** cuando haya una versión más reciente disponible.

Un mod `.dll` tiene acceso total a tu ordenador. Instala únicamente mods de autores en los que confíes.

### Es bueno saberlo

- **Archivos:** Los servidores se almacenan en `data/servers/<id>`, la configuración en `data/config` y los errores del panel en `data/panel.log`.
- **Memoria:** El límite es estricto. Si el servidor lo supera, se bloqueará.
- **Acceso de los jugadores:** Abre el puerto del juego y el puerto de consulta (UDP) en tu router. No se puede acceder al panel ni a RCON desde Internet.
- **El puerto 5080 está en uso:** Modifica `Port` en el archivo `appsettings.json`.
- **¿Has olvidado tu contraseña?** Cierra el panel, elimina `data/auth.json` y vuelve a iniciar el panel.

</details>

<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/it.svg" width="20" alt=""> <b>Italiano</b></summary>

**Gestore di server gratuito per il gioco Rust su Windows**

Un pannello di controllo per i server di gioco Rust su Windows. Consente di creare server, configurarli, visualizzare la console, installare plugin e aggiornarsi automaticamente. Funziona in un browser ed è accessibile solo da questo computer.

### Installazione

1. [AveMaria-win-x64.zip](../../releases/latest) (l'ultima versione)
2. Decomprimi l'archivio in una cartella separata. I server verranno salvati lì, nella cartella `data`, quindi avrai bisogno di almeno 15 GB di spazio libero per ogni server.
3. Avvia `AveMaria.exe`. Il pannello si aprirà nel tuo browser all'indirizzo http://localhost:5080. Crea una password al primo accesso.

Non è necessario installare .NET. Il programma non dispone di una firma digitale, pertanto Windows potrebbe visualizzare un avviso relativo a un editore sconosciuto.

Il programma non dispone di una finestra propria. Per chiuderlo, fai clic su **Chiudi il pannello** nel menu. I server Rust continueranno a funzionare e il pannello si ricollegherà ad essi al prossimo avvio.

### Funzionalità

| | |
|---|---|
| **Server** | Creazione di più server, download e aggiornamento di Rust tramite SteamCMD, avvio, arresto e riavvio automatico dopo un crash |
| **Risorse** | Core del processore separati e limite di memoria per ciascun server, grafici di carico |
| **Console** | Log e comandi del server in tempo reale |
| **server.cfg** | Campi, interruttori e tag al posto della modifica manuale. È disponibile anche la modalità testo |
| **uMod** | Installazione di uMod, ricerca dei plugin su umod.org e loro configurazione |
| **Harmony** | Mod Harmony (`.dll`) senza uMod: attivazione su un server in esecuzione, installazione e aggiornamento da GitHub |
| **Kits** | La nostra mod con i kit di oggetti, tradotta in 28 delle lingue del gioco. Descrizione in ucraino: [mods/Kits](mods/Kits/README.md) |
| **Aggiornamenti** | Il pannello verifica automaticamente la disponibilità di nuove versioni ed esegue gli aggiornamenti con un solo clic, senza interrompere il funzionamento dei server |
| **Lingue** | Ucraino e altre 9 lingue, tradotte con DeepL |

### Aggiornamento delle mod da GitHub

Nella scheda **Plugin**, fai clic su **Installa da GitHub** e specifica il repository. Il pannello scaricherà il file `.dll` dall'ultima versione disponibile, memorizzerà il repository e visualizzerà il pulsante **Aggiorna** quando sarà disponibile una versione più recente.

Una mod `.dll` ha pieno accesso al tuo computer. Installa solo mod di autori di cui ti fidi.

### Buono a sapersi

- **File:** I server sono memorizzati in `data/servers/<id>`, le impostazioni in `data/config` e gli errori del pannello in `data/panel.log`.
- **Memoria:** Il limite è rigido. Se il server lo supera, andrà in crash.
- **Accesso dei giocatori:** Apri la porta di gioco e quella di query (UDP) sul tuo router. Il pannello di controllo e RCON non sono accessibili da Internet.
- **La porta 5080 è occupata:** Modifica `Port` nel file `appsettings.json`.
- **Hai dimenticato la password?** Chiudi il pannello, elimina `data/auth.json` e riavvia il pannello.

</details>

<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/cs.svg" width="20" alt=""> <b>Čeština</b></summary>

**Bezplatný správce serverů pro hru Rust pro Windows**

Ovládací panel pro herní servery Rustu v systému Windows. Slouží k vytváření serverů, jejich konfiguraci, zobrazení konzole, instalaci pluginů a aktualizaci samotného panelu. Běží v prohlížeči a je přístupný pouze z tohoto počítače.

### Instalace

1. [AveMaria-win-x64.zip](../../releases/latest) (nejnovější verze)
2. Rozbalte archiv do samostatné složky. Servery budou uloženy právě tam, ve složce `data`, takže pro každý server budete potřebovat alespoň 15 GB volného místa.
3. Spusťte `AveMaria.exe`. V prohlížeči se otevře panel na adrese http://localhost:5080. Při prvním přihlášení si vytvořte heslo.

Není třeba instalovat .NET. Program nemá digitální podpis, takže vás Windows mohou upozornit na neznámého vydavatele.

Program nemá vlastní okno. Chcete-li jej zavřít, klikněte v nabídce na **Zavřít panel**. Servery Rustu budou i nadále běžet a panel se k nim při příštím spuštění znovu připojí.

### Funkce

| | |
|---|---|
| **Servery** | Vytvoření více serverů, stažení a aktualizace hry Rust přes SteamCMD, spuštění, zastavení a automatický restart po pádu |
| **Zdroje** | Samostatná procesorová jádra a limit paměti pro každý server, grafy zatížení |
| **Konzole** | Protokoly a příkazy serveru v reálném čase |
| **server.cfg** | Pole, přepínače a štítky namísto ruční úpravy. K dispozici je také textový režim |
| **uMod** | Instalace uModu, vyhledávání pluginů na umod.org a jejich konfigurace |
| **Harmony** | Modifikace Harmony (`.dll`) bez uMod: aktivace na běžícím serveru, instalace a aktualizace z GitHubu |
| **Kits** | Náš vlastní mod s balíčky předmětů, přeložený do 28 jazyků, v nichž je hra dostupná. Popis v ukrajinštině: [mods/Kits](mods/Kits/README.md) |
| **Aktualizace** | Panel automaticky vyhledává nové verze a provádí aktualizace jediným kliknutím, aniž by došlo k zastavení serverů |
| **Jazyky** | Ukrajinština a dalších 9 jazyků, přeloženo pomocí DeepL |

### Aktualizace modů z GitHubu

Na kartě **Pluginy** klikněte na **Instalace z GitHubu** a zadejte repozitář. Panel stáhne soubor `.dll` z nejnovější verze, zapamatuje si repozitář a zobrazí tlačítko **Aktualizovat**, jakmile bude k dispozici novější verze.

Mod `.dll` má plný přístup k vašemu počítači. Instalujte pouze mody od autorů, kterým důvěřujete.

### Dobré vědět

- **Soubory:** Servery jsou uloženy v `data/servers/<id>`, nastavení v `data/config` a chyby panelu v `data/panel.log`.
- **Paměť:** Limit je přísný. Pokud jej server překročí, dojde k jeho selhání.
- **Přístup hráčů:** Na svém routeru otevřete herní port a dotazovací port (UDP). K ovládacímu panelu a RCON není přístup z internetu.
- **Port 5080 je obsazen:** Změňte `Port` v souboru `appsettings.json`.
- **Zapomněli jste heslo?** Zavřete panel, odstraňte `data/auth.json` a panel znovu spusťte.

</details>

<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/ro.svg" width="20" alt=""> <b>Română</b></summary>

**Manager de server gratuit pentru jocul Rust pe Windows**

Un panou de control pentru serverele de jocuri Rust pe Windows. Acesta creează servere, le configurează, afișează consola, instalează pluginuri și se actualizează automat. Funcționează într-un browser și este accesibil numai de pe acest computer.

### Instalare

1. [AveMaria-win-x64.zip](../../releases/latest) (cea mai recentă versiune)
2. Dezarhivați arhiva într-un folder separat. Serverele vor fi stocate acolo, în folderul `data`, așa că veți avea nevoie de cel puțin 15 GB de spațiu liber pentru fiecare server.
3. Porniți `AveMaria.exe`. Panoul se va deschide în browserul dvs. la adresa http://localhost:5080. Creați o parolă atunci când vă conectați pentru prima dată.

Nu este necesar să instalați .NET. Programul nu are o semnătură digitală, așa că Windows s-ar putea să vă avertizeze cu privire la un editor necunoscut.

Programul nu are o fereastră proprie. Pentru a-l închide, faceți clic pe **Închide panoul** în meniu. Serverele Rust vor continua să funcționeze, iar panoul se va reconecta la ele la următoarea lansare.

### Funcții

| | |
|---|---|
| **Servere** | Crearea mai multor servere, descărcarea și actualizarea jocului Rust prin SteamCMD, pornirea, oprirea și repornirea automată după o blocare |
| **Resurse** | Nuclee de procesor separate și o limită de memorie pentru fiecare server, grafice de încărcare |
| **Consolă** | Jurnalul serverului și comenzile în timp real |
| **server.cfg** | Câmpuri, comutatoare și etichete în locul editării manuale. Este disponibil și modul text |
| **uMod** | Instalarea uMod, căutarea pluginurilor pe umod.org și configurarea acestora |
| **Harmony** | Moduri Harmony (`.dll`) fără uMod: activarea pe un server în funcțiune, instalarea și actualizarea de pe GitHub |
| **Kits** | Modul nostru propriu cu seturi de obiecte, tradus în 28 dintre limbile jocului. Descriere în ucraineană: [mods/Kits](mods/Kits/README.md) |
| **Actualizări** | Panoul verifică automat dacă există versiuni noi și efectuează actualizările cu un singur clic, fără a opri serverele |
| **Limbi** | Ucraineană și alte 9 limbi, traduse cu ajutorul DeepL |

### Actualizarea modurilor de pe GitHub

În fila **Pluginuri**, faceți clic pe **Instalează de pe GitHub** și specificați depozitul. Panoul va descărca fișierul `.dll` din cea mai recentă versiune, va memora depozitul și va afișa butonul **Actualizare** atunci când va fi disponibilă o versiune mai nouă.

Un mod `.dll` are acces complet la computerul dvs. Instalați numai moduri de la autori în care aveți încredere.

### Bine de știut

- **Fișiere:** Serverele sunt stocate în `data/servers/<id>`, setările în `data/config`, iar erorile din panoul de control în `data/panel.log`.
- **Memorie:** Limita este strictă. Dacă serverul o depășește, se va bloca.
- **Accesul jucătorilor:** Deschideți portul jocului și portul de interogare (UDP) pe router. Panoul de control și RCON nu sunt accesibile de pe internet.
- **Portul 5080 este ocupat:** Modificați `Port` în fișierul `appsettings.json`.
- **Ați uitat parola?** Închideți panoul, ștergeți `data/auth.json` și reporniți panoul.

</details>

<details>
<summary><img src="src/AveMaria.Panel/wwwroot/flags/tr.svg" width="20" alt=""> <b>Türkçe</b></summary>

**Windows'ta Rust oyunu için ücretsiz sunucu yöneticisi**

Windows üzerinde çalışan Rust oyun sunucuları için bir kontrol paneli. Sunucular oluşturur, bunları yapılandırır, konsolu görüntüler, eklentileri yükler ve kendini günceller. Bir tarayıcıda çalışır ve yalnızca bu bilgisayardan erişilebilir.

### Kurulum

1. [AveMaria-win-x64.zip](../../releases/latest) (en son sürüm)
2. Arşivi ayrı bir klasöre açın. Sunucular, `data` klasöründe saklanacaktır; bu nedenle her sunucu için en az 15 GB boş alana ihtiyacınız olacaktır.
3. `AveMaria.exe`’ı başlatın. Panel, tarayıcınızda http://localhost:5080 adresinde açılacaktır. İlk kez oturum açtığınızda bir şifre oluşturun.

.NET'i yüklemenize gerek yoktur. Programın dijital imzası bulunmadığından, Windows bilinmeyen bir yayıncı konusunda sizi uyarabilir.

Programın kendine ait bir penceresi yoktur. Programı kapatmak için menüden **Paneli kapat** seçeneğine tıklayın. Rust sunucuları çalışmaya devam edecek ve panel, bir sonraki başlatıldığında bu sunuculara yeniden bağlanacaktır.

### Özellikler

| | |
|---|---|
| **Sunucular** | Birden fazla sunucu oluşturma, SteamCMD aracılığıyla Rust'u indirme ve güncelleme, başlatma, durdurma ve çökme sonrasında otomatik olarak yeniden başlatma |
| **Kaynaklar** | Her sunucu için ayrı işlemci çekirdekleri ve bellek sınırı, yük grafikleri |
| **Konsol** | Gerçek zamanlı sunucu günlükleri ve komutlar |
| **server.cfg** | Manuel düzenleme yerine alanlar, anahtarlar ve etiketler. Metin modu da kullanılabilir |
| **uMod** | uMod'u yükleme, umod.org'da eklentileri arama ve bunları yapılandırma |
| **Harmony** | uMod gerektirmeyen Harmony modları (`.dll`): Çalışır durumdaki bir sunucuda etkinleştirme, GitHub'dan yükleme ve güncelleme |
| **Kits** | Oyunun 28 diline çevrilmiş, eşya setleri içeren kendi modumuz. Ukraynaca açıklama: [mods/Kits](mods/Kits/README.md) |
| **Güncellemeler** | Panel, sunucuları durdurmadan tek bir tıklamayla yeni sürümleri otomatik olarak kontrol eder ve güncelleme yapar |
| **Diller** | Ukraynaca ve diğer 9 dil; DeepL kullanılarak çevrilmiştir |

### GitHub'dan modları güncelleme

**Eklentiler** sekmesinde, **GitHub'dan yükle** öğesine tıklayın ve depoyu belirtin. Panel, en son sürümden `.dll` dosyasını indirecek, depoyu kaydedecek ve daha yeni bir sürüm çıktığında **Güncelle** düğmesini gösterecektir.

`.dll` modu, bilgisayarınıza tam erişim hakkına sahiptir. Yalnızca güvendiğiniz yazarların modlarını yükleyin.

### Bilginiz olsun

- **Dosyalar:** Sunucular `data/servers/<id>`'da, ayarlar `data/config`'de ve panel hataları `data/panel.log`'de saklanır.
- **Bellek:** Sınır katıdır. Sunucu bu sınırı aşarsa, çökecektir.
- **Oyuncu erişimi:** Yönlendiricinizde oyun bağlantı noktasını ve sorgu bağlantı noktasını (UDP) açın. Panele ve RCON’a internet üzerinden erişilemez.
- **5080 numaralı bağlantı noktası kullanılıyor:** `appsettings.json` dosyasındaki `Port` değerini değiştirin.
- **Şifrenizi mi unuttunuz?** Paneli kapatın, `data/auth.json` öğesini silin ve paneli yeniden başlatın.

</details>

<!-- /langs -->

**Безкоштовний менеджер серверів Rust для Windows.** Панель керування для створення й налаштування серверів гри Rust на своєму ПК. Показує консоль, ставить плагіни uMod (Oxide) і Harmony-моди, оновлює Rust і саму себе. Працює у браузері, доступна лише з цього ПК.

![Огляд](docs/screenshots/overview.png)

## Встановлення

1. Завантажте `AveMaria-win-x64.zip` з [останнього випуску](../../releases/latest).
2. Розпакуйте в окрему теку. Сервери зберігатимуться там само, у теці `data`, тож потрібно щонайменше 15 ГБ вільного місця на кожен.
3. Запустіть `AveMaria.exe`. Панель відкриється у браузері за адресою http://localhost:5080. Під час першого входу створіть пароль.

Встановлювати .NET не треба. Програма не підписана, тому Windows може попередити про невідомого видавця.

Вікна в програми немає. Щоб закрити її, натисніть «Закрити панель» у меню. Сервери Rust працюватимуть далі, а після наступного запуску панель знову до них підключиться.

## Що вміє

| | |
|---|---|
| **Сервери** | Створення кількох серверів, завантаження й оновлення Rust через SteamCMD, запуск, зупинка, перезапуск після збою |
| **Ресурси** | Окремі ядра процесора й ліміт памʼяті для кожного сервера, графіки навантаження |
| **Консоль** | Журнал сервера наживо й команди |
| **server.cfg** | Поля, перемикачі й теги замість ручного редагування. Текстовий режим теж є |
| **uMod** | Встановлення, пошук плагінів на umod.org, їхні налаштування |
| **Harmony** | Моди `.dll` без uMod: увімкнення на працюючому сервері, встановлення й оновлення з GitHub |
| **Kits** | Власний мод з наборами предметів, 28 мов гри. Опис у [mods/Kits](mods/Kits/README.md) |
| **Оновлення** | Панель сама перевіряє нові версії й оновлюється кнопкою, не зупиняючи серверів |
| **Мови** | Українська та 9 перекладів, зроблених через DeepL |

### Консоль
![Консоль](docs/screenshots/console.png)

### Налаштування сервера
![Налаштування](docs/screenshots/settings.png)

### server.cfg
![server.cfg](docs/screenshots/server-cfg.png)

### Harmony-моди
![Плагіни](docs/screenshots/plugins.png)

### Оновлення панелі
![Оновлення](docs/screenshots/update.png)

### Мови
![Мови](docs/screenshots/languages.png)

На скрінах тестові сервери.

## Оновлення модів із GitHub

На вкладці «Плагіни» натисніть «Встановити з GitHub» і вкажіть репозиторій. Панель візьме `.dll` з останнього випуску, памʼятатиме репозиторій і покаже кнопку «Оновити», коли версія стане новішою. Для мода, завантаженого вручну, натисніть «GitHub» поруч із ним. Якщо автор вказав версію нижчу за встановлену, панель її не пропонує.

Мод `.dll` має повний доступ до ПК. Ставте лише від авторів, яким довіряєте.

## Корисно знати

- **Файли:** сервери в `data/servers/<id>`, налаштування в `data/config`, помилки панелі в `data/panel.log`.
- **Памʼять:** ліміт жорсткий. Якщо його перевищити, сервер аварійно завершиться.
- **Доступ гравців:** відкрийте на роутері UDP-порти гри та запитів. Панель і RCON назовні не відкриваються.
- **Порт 5080 зайнятий:** змініть `Port` в `appsettings.json`.
- **Забули пароль:** закрийте панель, видаліть `data/auth.json` і запустіть її знову.

## Розробка

Потрібен .NET 11 SDK. `build.cmd` збирає панель у `dist`, `start.cmd` запускає її.

```
dotnet test tests/AveMaria.Tests
node --test tests/web/*.test.mjs
node tools/strings.mjs
```

- `tests/FakeRust` імітує `RustDedicated.exe`, тому гра для тестів не потрібна.
- Не запускайте панель через `dotnet run`: коли його закрити, він завершить і сервери.
- Новий текст в інтерфейсі пишіть як `tr('Текст')`. `node tools/strings.mjs` покаже, чого бракує в перекладах.
- **Новий випуск:** `release.cmd 1.2.3` перевіряє код і готує `AveMaria-win-x64.zip` та `Kits.dll` у теці `release`. Далі `git tag v1.2.3`, `git push origin main v1.2.3`, і обидва файли треба додати на сторінці нового випуску на GitHub. Назви файлів не змінюйте: за ними панель шукає оновлення. Сам мод збирається окремо, бо потребує файлів гри.
