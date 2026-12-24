# Built by build-rpm.sh from an already published linux-x64 folder, so there is no %prep or %build.
%global debug_package %{nil}
%global __strip /bin/true
%global __os_install_post %{nil}
AutoReqProv: no

Name:           vaulttube
Version:        %{vt_version}
Release:        1
Summary:        Private YouTube desktop client
License:        Proprietary
URL:            https://github.com/or8it-dev/VaultTube
BuildArch:      x86_64
Requires:       mpv-libs, mpv, openssl-libs, zlib
Recommends:     libnotify, polkit

%description
VaultTube plays YouTube in an embedded mpv player (4K, 60fps), downloads videos
with yt-dlp, follows channels and sends desktop notifications.

%install
install -d %{buildroot}/usr/lib/vaulttube %{buildroot}/usr/bin %{buildroot}/usr/share/applications
install -d %{buildroot}/usr/share/icons/hicolor/256x256/apps %{buildroot}/usr/share/icons/hicolor/scalable/apps
cp -a %{vt_publish}/. %{buildroot}/usr/lib/vaulttube/
chmod 755 %{buildroot}/usr/lib/vaulttube/VaultTube
touch %{buildroot}/usr/lib/vaulttube/.package-rpm
ln -s ../lib/vaulttube/VaultTube %{buildroot}/usr/bin/vaulttube
install -m 644 %{vt_dir}/vaulttube.desktop %{buildroot}/usr/share/applications/vaulttube.desktop
install -m 644 %{vt_dir}/vaulttube.png %{buildroot}/usr/share/icons/hicolor/256x256/apps/vaulttube.png
install -m 644 %{vt_dir}/vaulttube.svg %{buildroot}/usr/share/icons/hicolor/scalable/apps/vaulttube.svg

%files
/usr/lib/vaulttube
/usr/bin/vaulttube
/usr/share/applications/vaulttube.desktop
/usr/share/icons/hicolor/256x256/apps/vaulttube.png
/usr/share/icons/hicolor/scalable/apps/vaulttube.svg

%changelog
* Wed Dec 23 2026 or8it-dev <noreply@users.noreply.github.com> - %{version}-1
- Automated build
