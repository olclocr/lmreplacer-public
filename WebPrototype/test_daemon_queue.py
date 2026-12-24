import multiprocessing, time

def worker(q):
    q.put("hello")
    # time.sleep(0.1) # if this is missing, does it fail?

if __name__ == "__main__":
    multiprocessing.set_start_method("spawn")
    q = multiprocessing.Queue()
    p = multiprocessing.Process(target=worker, args=(q,), daemon=True)
    p.start()
    p.join(2.0)
    
    if q.empty():
        print(f"Queue is empty! Exit code: {p.exitcode}")
    else:
        print(f"Queue has: {q.get()}")
