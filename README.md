<p align="center">
  <img src="development-logo.png" width=128 height=128>
  <h3 align="center">WpfGram</h3>

  <p align="center">
    Telegram for Windows in WPF
  </p>
</p>
<br>

<a name="screenshots"></a>
## Screenshots
![1](/ScreenShots/Screen1.png)
![2](/ScreenShots/Screen2.png)

<a name="build"></a>
## Build

WpfGram needs your own Telegram API credentials. They are not stored in the repository.

1. Sign in at [my.telegram.org](https://my.telegram.org), open **API development tools** and create an application. Copy its `api_id` and `api_hash`.
2. Create `WpfGram/appsettings.local.json` next to `appsettings.json` (this file is git-ignored):

   ```json
   {
     "Telegram": {
       "ApiId": 1234567,
       "ApiHash": "0123456789abcdef0123456789abcdef"
     }
   }
   ```

3. Build and run:

   ```
   dotnet build WpfGram.sln
   ```

Settings are read in this order, each overriding the previous one:

1. `appsettings.json` (committed, keys left empty)
2. `appsettings.local.json` (local, git-ignored)
3. Environment variables `WPFGRAM_Telegram__ApiId` and `WPFGRAM_Telegram__ApiHash`

If no credentials are found, the app shows an error and exits.
