package main

import (
	"encoding/binary"
	"hash/fnv"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestMonoAllocationStatusRequiresACommittedHeader(t *testing.T) {
	const run = "12345678123456781234567812345678"
	const size = 4984832
	path := filepath.Join(t.TempDir(), monoAllocationFile)
	file, err := os.Create(path)
	if err != nil {
		t.Fatal(err)
	}
	defer file.Close()
	if err := file.Truncate(size); err != nil {
		t.Fatal(err)
	}
	if _, err := file.WriteAt([]byte("CDMONO1,"+run+"\n"), 0); err != nil {
		t.Fatal(err)
	}
	check := func(want string) {
		t.Helper()
		if got := monoAllocationStatus(path, run, size); !strings.Contains(got, want) ||
			want == "enthalten" && got != want {
			t.Fatalf("got %q, want %q", got, want)
		}
	}
	check("kein bestaetigter Header")
	write := func(offset int64, sequence, writerError uint64, valid bool) {
		t.Helper()
		var header [256]byte
		binary.LittleEndian.PutUint64(header[8:16], sequence)
		binary.LittleEndian.PutUint32(header[16:20], size)
		binary.LittleEndian.PutUint32(header[20:24], 1024)
		binary.LittleEndian.PutUint64(header[80:88], writerError)
		if valid {
			checksum := fnv.New64a()
			_, _ = checksum.Write(header[8:])
			binary.LittleEndian.PutUint64(header[:8], checksum.Sum64())
		}
		if _, err := file.WriteAt(header[:], offset); err != nil {
			t.Fatal(err)
		}
	}
	write(64, 1, 0, true)
	write(320, 2, 0, false)
	check("enthalten")
	write(320, 2, 112, true)
	check("Fehlercode 112")
	write(64, 3, 0, true)
	check("enthalten")
}
