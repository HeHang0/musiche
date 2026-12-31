package main

import (
	"sync"
	"testing"
	"time"
)

func TestRoomPlaybackDeadline(t *testing.T) {
	now := time.Now().UTC()
	for _, tc := range []struct {
		name                   string
		length, position       int64
		paused, empty, advance bool
	}{
		{"playing", 60000, 59999, false, false, false},
		{"grace", 60000, 69999, false, false, false},
		{"overdue", 60000, 70000, false, false, true},
		{"legacy seconds", 60, 70000, false, false, true},
		{"unknown", 0, 90000, false, false, false},
		{"paused", 60000, 90000, true, false, false},
		{"empty", 60000, 90000, false, true, false},
	} {
		t.Run(tc.name, func(t *testing.T) {
			r := &Room{path: t.TempDir(), state: RoomState{
				Current:  &QueueItem{ID: "a", Music: Music{Type: "migu", Length: tc.length}},
				Queue:    []QueueItem{{ID: "b"}, {ID: "c"}},
				Playback: PlaybackState{Playing: !tc.paused, UpdatedAt: now.Add(-time.Duration(tc.position) * time.Millisecond)},
			}}
			if !tc.empty {
				r.connections = map[*RoomConnection]struct{}{nil: {}}
			}
			msg, err := r.finishTrackLocked("", "", now)
			if err != nil || (msg != nil) != tc.advance {
				t.Fatalf("advance=%v, err=%v", msg != nil, err)
			}
			if tc.advance || tc.paused {
				if msg, err := r.finishTrackLocked("a", "admin", now); err != nil || msg != nil {
					t.Fatal("late end advanced queue")
				}
			}
			if tc.advance && (r.state.Current.ID != "b" || len(r.state.History) != 1 || r.state.Version != 1) {
				t.Fatal("incorrect advance")
			}
		})
	}
}

func TestRepeatIgnoresDuplicateEnd(t *testing.T) {
	r := &Room{path: t.TempDir(), state: RoomState{Current: &QueueItem{ID: "a"}, QueueLoop: true, Playback: PlaybackState{Playing: true}}}
	for i := 0; i < 2; i++ {
		if err := r.finishTrack("a", "admin", time.Now()); err != nil {
			t.Fatal(err)
		}
	}
	if r.state.Version != 1 || r.state.Current.ID == "a" || len(r.state.History) != 1 {
		t.Fatal("repeat was advanced twice")
	}
}

func TestConcurrentTrackEndAndTimer(t *testing.T) {
	now := time.Now().UTC()
	room := &Room{path: t.TempDir(), state: RoomState{
		Current:  &QueueItem{ID: "a", Music: Music{Length: 60000}},
		Queue:    []QueueItem{{ID: "b"}, {ID: "c"}},
		Playback: PlaybackState{Playing: true, UpdatedAt: now.Add(-time.Minute * 2)},
	}}
	store := &RoomStore{rooms: map[string]*Room{"test": room}}
	sender := &recordingRoomEventSender{}
	conn := &RoomConnection{store: store, room: room, sender: sender}
	room.connections = map[*RoomConnection]struct{}{conn: {}}
	var wg sync.WaitGroup
	for i := 0; i < 4; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			if err := room.finishTrack("a", "admin", now); err != nil {
				t.Error(err)
			}
		}()
	}
	store.advanceOverdueTracks(now)
	wg.Wait()
	if room.state.Current.ID != "b" || room.state.Version != 1 || len(sender.events) != 2 ||
		sender.events[0].Type != "snapshot" || sender.events[1].Type != "chat" {
		t.Fatal("expected one switch and one snapshot/chat pair")
	}
}

func TestSharedURLSurvivesListenerRetry(t *testing.T) {
	resolver := newResolver(Config{AudioCacheTTL: time.Minute})
	room := &Room{}
	music := Music{ID: "id", Type: "cloud", URL: "https://example.org/audio"}
	key := resolver.cacheKey("", music, "")
	resolver.cache[key] = resolvedCacheItem{music: music, created: time.Now().Add(-time.Second * 10)}
	got, err := resolver.resolve(room, music, "", true)
	if err != nil || got.URL != music.URL {
		t.Fatal("lost shared address on recovery")
	}
}
