# Security Policy

## Supported versions

Lanternfish is in alpha. Only the latest version published to the Microsoft Store is supported;
fixes are not backported.

## Reporting a vulnerability

Please report security issues privately rather than opening a public issue.

- Email **lanternfishsupport@gmail.com**, or
- Use GitHub's [private vulnerability reporting](https://docs.github.com/code-security/security-advisories/guidance-on-reporting-and-writing/privately-reporting-a-security-vulnerability)
  on this repository.

Please include the app version (Settings → About), the platform, and enough detail to reproduce.
You should get an acknowledgement within a week. This is a one-person hobby project, so there is
no bounty and no guaranteed fix timeline, but credible reports will be taken seriously and
credited unless you'd rather not be.

## What's in scope

Lanternfish holds credentials for servers you configure, so the things most worth reporting are:

- Credentials or tokens leaking somewhere they shouldn't — logs, crash output, on-screen text,
  cached files, or a request to a host you didn't configure.
- The app talking to a network host other than a source you added or the lyrics service you
  opted into (Settings → Library → "Fetch missing lyrics online").
- A configured server being able to make the app do something beyond serving music — for
  instance, a malicious response causing file access outside the app's own storage.
- Anything that lets one console user reach another profile's sources or saved logins.

## What's out of scope

- **Credentials stored on the console.** Server logins are kept in Windows' Credential Locker,
  which is the platform's own protected store and is scoped per signed-in account. An attacker
  who already has your unlocked console and profile is outside this app's threat model.
- **Plain HTTP to your own server.** Lanternfish will connect over HTTP because most self-hosted
  servers on a LAN are HTTP-only. It warns before downgrading from HTTPS and never does it
  silently, which is the behaviour we consider correct — see the connect flow.
- Anything requiring Xbox Developer Mode or a modified package.
- Vulnerabilities in Jellyfin, Emby, Navidrome, or other servers — please report those upstream.

## What the app sends where

Stated fully in the [privacy policy](docs/privacy-policy.html): nothing is collected by the
developer, there is no analytics and there are no ads. Network traffic goes only to the servers
you configure, plus LRCLIB if you leave the optional online lyrics lookup enabled.
