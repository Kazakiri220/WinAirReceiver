# Legal Notes

This is an engineering note, not legal advice.

## License

WinAirReceiver is GPL-3.0-or-later. The intent is to prevent closed-source integration or redistribution of derivative versions while allowing open-source collaboration.

## Compatibility

Prefer dependencies under MIT, BSD, ISC, Apache-2.0, MPL-2.0, or other GPLv3-compatible terms. Avoid dependencies with unclear provenance or incompatible redistribution terms.

## Apple and AirPlay

WinAirReceiver is not affiliated with, endorsed by, or certified by Apple. AirPlay, iPhone, iPad, and related marks belong to Apple.

The project scope is local-network audio reception. It does not support DRM playback, video, screen mirroring, or circumvention of protected content.

## RAOP Key Handling

Traditional AirPlay 1 / RAOP compatibility may involve key material used by older open-source receiver implementations. This must be treated as an explicit risk area.

Implementation rule:

- Keep key handling behind an interface.
- Do not copy key handling implementation code from legacy receivers.
- Prefer loading sensitive key material from local configuration during development/testing.
- Decide separately whether public release builds embed, omit, or require user-provided key material.
- Never log private key material, decrypted session keys, full Authorization headers, or passwords.