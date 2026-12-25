# Dragon AR Warriors

Android ka AR fighting game. Aapke asli room me do 3D human fighters udte aur ladte hain: bot ke saath (offline) ya dost ke saath (hotspot / Wi-Fi).

Unity 6000.3.8f1, URP, AR Foundation + ARCore, C#.

> **Zaroori:** is code se APK abhi tak **nahi bana** hai aur game **kisi phone par nahi chala** hai. Neeche "Kya test hua hai" padhiye.

## Game me kya hai

**Fight**
- Poori 3D udaan: joystick (camera ke hisaab se), UP / DOWN, FLY / LAND, floor par tap karke move, BOOST, DASH
- PUNCH (combo), KICK, BLOCK, perfect block se COUNTER, DODGE, CHARGE
- BALL, BLAST, BEAM, WAVE, SHOCK, AURA, SHIELD, ULTIMATE, aur BEAM CLASH (PUNCH jaldi jaldi dabaiye)

**Modes**
- Bot: Easy / Medium / Hard (bina internet)
- Dost: hotspot / Wi-Fi par room khud dikhta hai, ya room code + IP se join
- Online: room code, aapke apne relay server se
- Chhota tutorial

**AR**
- Floor scan, arena rakhna aur hatana, table / half / life size, small / medium / large arena
- Light estimation, contact shadow, depth wale phones par real cheezon ke peeche chhupna
- Printed marker se dono phones ka arena ek jagah (optional)

**Screens aur settings**
- English / Hindi, fighter select (3D preview), HP / energy / timer / combo / damage numbers
- Buttons ko hilana aur chhota bada karna, left-handed mode, sensitivity, lock-on
- Music, effects, vibration, graphics Auto / Low / Medium / High, FPS

## Kya test hua hai

| Cheez | Haal |
|---|---|
| Game logic aur networking (asli UDP packets, ek hi computer par) | 64 automated tests pass |
| Relay server | Build hua aur chala |
| Unity ka C# code | Unity ke reference source ke saath type-check, 0 errors |
| Animations, model detail levels, icons, Hindi text | Render karke dekhe |
| Unity Editor me chalana, APK banana | **Nahi hua** |
| Asli phone, AR, do phones, printed marker | **Test nahi hua** |

Type-check sirf batata hai ki code compile hona chahiye. Screen ka layout, AR, aawaz aur do phones ka connection pehli baar aapke phone par hi pata chalega, isliye kuch fixes lag sakte hain. Jaanch ki list: [Documentation/TESTING.md](Documentation/TESTING.md).

## GitHub par upload

Computer par [GitHub Desktop](https://desktop.github.com) use kijiye.

1. Zip files ko ek hi folder me extract kijiye (sab parts ek saath merge hone chahiye).
2. GitHub Desktop > File > Add local repository > `DRAGON-AR-WARRIORS` folder > "create a repository" > Publish.

Browser se drag-and-drop mat kijiye: ek baar me sirf 100 files jaati hain aur chhupa hua `.github` folder chhoot sakta hai.

## APK banana (GitHub Actions)

Ek baar computer chahiye, Unity licence file ke liye.

1. [Unity Hub](https://unity.com/download) install karke login kijiye.
2. Unity Hub > Preferences > Licenses > Add > **Get a free personal license**.
3. Licence file kholiye. Windows: `C:\ProgramData\Unity\Unity_lic.ulf`, Mac: `/Library/Application Support/Unity/Unity_lic.ulf`.
4. Repository > Settings > Secrets and variables > Actions me 3 secrets banaiye:
   - `UNITY_LICENSE`: us file ka poora text
   - `UNITY_EMAIL`: Unity email
   - `UNITY_PASSWORD`: Unity password
5. Actions tab > **Android build** > Run workflow > `apk`.
6. Run ke neeche **Artifacts** se zip download karke APK phone par install kijiye.

Ye secrets kisi ko mat bhejiye, na chat me, na code me.

Pehli baar build fail ho sakta hai. Actions log ka pehla laal error copy karke bhejiye.

### Release

```
git tag v1.0.0
git push origin v1.0.0
```

Tag push karne par APK **GitHub Releases** me lag jaata hai. (GitHub Desktop: History > commit par right click > Create Tag, phir Push.)

### Apni signing key (optional, Play Store ke liye zaroori)

Bina apni key ke har build ek naye debug key se sign hota hai, isliye naya APK install karne se pehle purana app **uninstall** karna pad sakta hai. Aisa AAB Play Store accept nahi karta.

```
keytool -genkey -v -keystore release.keystore -alias dragon -keyalg RSA -keysize 2048 -validity 10000
base64 -w0 release.keystore > keystore.txt
```

Secrets: `ANDROID_KEYSTORE_BASE64` (keystore.txt ka text), `ANDROID_KEYSTORE_PASS`, `ANDROID_KEYALIAS_NAME` (`dragon`), `ANDROID_KEYALIAS_PASS`. Keystore file aur password sambhal kar rakhiye, repository me kabhi mat daaliye. Play Store ke liye Run workflow me `aab` chuniye.

### Computer par Unity se (bina Actions)

Unity 6000.3.8f1 (Android Build Support ke saath) me folder kholiye, phir menu **Dragon AR > Build APK**.

## Phone

ARCore support wala Android (API 26+). Play Store me "Google Play Services for AR" install ho pa raha hai ya nahi, isse check kijiye.

## Kaise khelein

**Bot:** PLAY VS BOT > START FIGHT > camera floor par ghumaiye > ring dikhe to PLACE ARENA.

**Dost ke saath (hotspot / Wi-Fi):**
1. Dono phones ek hi Wi-Fi par, ya ek phone ka hotspot on karke doosra usse jodiye.
2. Phone A: PLAY WITH FRIEND > CREATE ROOM. Phone B: JOIN ROOM.
3. Phone B par room list me dikhega. Na dikhe to room code aur Phone A par likha address daaliye.
4. Dono PLACE ARENA karein, B "ready" dabaye, A START FIGHT dabaye.

**Printed marker:** `Documentation/PRINT_arena_marker_20cm.png` ko 20 cm chauda print karke floor par rakhiye, dono phones me PRINTED MARKER: ON.

## Online relay server (optional)

Kisi aise computer ya VPS par jiska UDP port 47778 khula ho (.NET 8 chahiye):

```
dotnet run -c Release --project Tools/RelayServer
```

Game me ONLINE (SERVER) chuniye aur server ka address daaliye. Koi ready server saath nahi aata. Relay par password nahi hai aur data encrypted nahi hai, isliye ise sirf doston ke saath khelne ke liye chalaiye.

## Seemayein (limits)

- Udaan, energy attacks aur hit ki animations haath se banayi hain; punch, kick, walk, run, victory motion capture se
- Models ka sabse detailed level (lagbhag 24k triangles) original model ko subdivide karke bana hai
- Sounds code se bani hain, announcer ek speech engine ki aawaz hai
- Baal aur kapde alag se nahi hilte
- Dono phones par arena alag jagah ho sakta hai (marker se ek jagah aata hai)
- Host phone fight ka faisla karta hai, isliye dost ke phone par thoda delay ho sakta hai
- Internet online play ke liye aapka apna server chahiye

## Developers

- `Assets/Scripts/Core`: Unity se alag game logic aur networking. Test: `dotnet run --project Tools/CoreTests`
- `Assets/Scripts/Game`: AR, fighters, effects, HUD, screens
- `Assets/Editor`: project settings, materials, scene aur build code se banate hain
- Fighter stats aur attacks: `Assets/Scripts/Core/Definitions.cs`
- `Tools/build_animations.py` (Blender), `Tools/make_audio.py`, `Tools/make_ui.py` (strings: `Tools/strings.tsv`)
- Git LFS use nahi kiya: saari files GitHub ki limit se kaafi chhoti hain

Licences: [ASSETS.md](ASSETS.md), [LICENSE](LICENSE). Badlav: [CHANGELOG.md](CHANGELOG.md).
