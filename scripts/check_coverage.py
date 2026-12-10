"""Fail when line coverage of a package in a Cobertura report is below a threshold."""
import sys
import xml.etree.ElementTree as ET


def main() -> int:
    if len(sys.argv) != 4:
        print("usage: check_coverage.py <cobertura.xml> <package-name> <min-percent>")
        return 2
    report, package, minimum = sys.argv[1], sys.argv[2], float(sys.argv[3])
    root = ET.parse(report).getroot()
    for pkg in root.iter("package"):
        if pkg.get("name") == package:
            rate = float(pkg.get("line-rate", "0")) * 100
            print(f"{package}: {rate:.1f}% line coverage (minimum {minimum:.0f}%)")
            return 0 if rate >= minimum else 1
    print(f"package {package} not found in {report}")
    return 1


if __name__ == "__main__":
    sys.exit(main())
