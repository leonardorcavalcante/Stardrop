{
  description = "Stardrop mod manager";
  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";
  outputs = { self, nixpkgs }: let
    each = nixpkgs.lib.genAttrs [ "x86_64-linux" "aarch64-linux" ];
  in {
    packages = each (system: let pkgs = nixpkgs.legacyPackages.${system}; in {
      default = pkgs.buildDotnetModule {
        pname = "stardrop";
        version = "1.11.0";
        src = ./.;
        projectFile = "Stardrop/Stardrop.csproj";
        nugetDeps = ./deps.json;
        dotnet-sdk = pkgs.dotnetCorePackages.sdk_8_0;
        dotnet-runtime = pkgs.dotnetCorePackages.runtime_8_0;
        dotnetFlags = [ "-p:PublishSingleFile=false" ];
        executables = [ "Stardrop" ];
        makeWrapperArgs = [ "--prefix" "PATH" ":" (pkgs.lib.makeBinPath [ pkgs.libsecret pkgs.xdg-utils ]) ];
        runtimeDeps = with pkgs; [ fontconfig libice libsm libx11 libxext libxrandr libxcursor libxi libglvnd ];
        postInstall = ''
          mkdir -p $out/share/applications
          substitute ${./stardrop.desktop} $out/share/applications/stardrop.desktop --replace-fail @executable@ $out/bin/Stardrop
        '';
        meta.mainProgram = "Stardrop";
      };
    });
    devShells = each (system: let pkgs = nixpkgs.legacyPackages.${system}; in {
      default = pkgs.mkShell { packages = [ pkgs.dotnetCorePackages.sdk_8_0 ]; inputsFrom = [ self.packages.${system}.default ]; };
    });
  };
}
